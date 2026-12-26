using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Domain.Entries;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Loans;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Loans;

/// <summary>A loan, its installments (in SeqNo order) and its live allocations, loaded under the row locks.</summary>
internal sealed class LoanState(Loan loan, List<LoanInstallment> installments, List<LoanAllocation> live)
{
    public Loan Loan { get; } = loan;
    public List<LoanInstallment> Installments { get; } = installments;
    public List<LoanAllocation> Live { get; } = live;

    public IReadOnlyList<LoanScheduleRow> Rows => [.. Installments.Select(i => new LoanScheduleRow(i.SeqNo, i.DueDate, i.Amount, i.PaidAmount))];
}

/// <summary>A collection's oldest-first parts.</summary>
internal sealed record LoanCollectionPlan(IReadOnlyList<(Guid InstallmentId, decimal Amount)> Parts);

/// <summary>
/// The money side of a loan, in one place (rev. 2 §3.1-3.2): the row locks, the payout's schedule, the oldest-first
/// allocation of an approved collection, un-allocation on its reversal, and the payout reversal.
/// <para>
/// <b>Lock order (plan §6): document row → (sponsorship …) → the loan row → its installments (by Id) → (settled entry) →
/// accounts.</b> <see cref="LockAsync"/> takes the loan row and then every installment row <c>FOR UPDATE</c>, and only
/// then reads them (the "reader after lock" rule). <c>TransactionApproval</c> calls it after the document lock and before
/// the account lock; the loan cancel takes the payout document first, then this; a write-off entry from before
/// the one-step write-off is locked first, then this. None takes the loan before a document, so no two paths wait on each other in reverse.
/// </para>
/// <para>The apply methods add and remove rows of a loan the caller already loaded through <see cref="LockAsync"/> (which
/// scopes it with <c>ApplyFundScope</c>), so they write through <c>db.Add</c>/<c>db.RemoveRange</c> and never read a
/// fund-scoped set themselves - no AMS0002 pragma is needed.</para>
/// </summary>
internal static class LoanLedger
{
    public static async Task<LoanState?> LockAsync(FinanceDbContext db, IFundContext fundContext, Guid loanId, CancellationToken ct)
    {
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"Loans\" WHERE \"Id\" = {loanId} FOR UPDATE").ToListAsync(ct);
        await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"LoanInstallments\" WHERE \"LoanId\" = {loanId} ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(ct);

        Loan? loan = await db.Loans.ApplyFundScope(fundContext).FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null)
        {
            return null;
        }

        List<LoanInstallment> installments = await db.LoanInstallments.Where(i => i.LoanId == loanId).OrderBy(i => i.SeqNo).ToListAsync(ct);
        List<LoanAllocation> live = await db.LoanAllocations.Where(a => a.LoanId == loanId && !a.IsReversed).ToListAsync(ct);
        return new LoanState(loan, installments, live);
    }

    /// <summary>
    /// The approval checks of a loan document, before anything is posted (§3.1-3.2). <paramref name="doc"/> is the
    /// document being approved; <paramref name="original"/> the one it reverses, if any. A collection gets its plan.
    /// </summary>
    /// <para>R2-FIX-1 (I-4): <paramref name="pendingCollections"/> is Σ the loan's PendingApproval collections, read after
    /// the lock; a payout reversal is refused while it is above 0 (409 <c>Loan.HasPendingCollections</c>).</para>
    public static Result<LoanCollectionPlan?> CheckApproval(LoanState state, FinancialTransaction doc, FinancialTransaction? original, decimal pendingCollections = 0)
    {
        Loan loan = state.Loan;
        switch (doc.Type)
        {
            case TransactionType.Expense:
                return loan.Status == LoanStatus.PayoutPending && loan.PayoutTransactionId == doc.Id
                    ? Result.Success<LoanCollectionPlan?>(null)
                    : Result.Failure<LoanCollectionPlan?>(LoanErrors.NotPayable);

            case TransactionType.Income:
                if (loan.Status != LoanStatus.Active)
                {
                    return Result.Failure<LoanCollectionPlan?>(loan.Status == LoanStatus.Paid ? LoanErrors.Overpaid(0) : LoanErrors.NotActive);
                }

                // R2-FIX-2 (F-2): the create's before-opening rule, re-checked under the loan lock.
                if (LoanCollectionRules.BeforeOpening(loan, doc.Date) is Error beforeOpening)
                {
                    return Result.Failure<LoanCollectionPlan?>(beforeOpening);
                }

                return PlanCollection(state, doc.Amount);

            case TransactionType.Reversal when original?.Type == TransactionType.Expense:
                // §3.1: a payout reversal needs no live collection (reverse them first); the reversal stays Pending.
                if (state.Live.Count > 0 || loan.CollectedAmount > 0 || loan.Status is not (LoanStatus.Active or LoanStatus.Paid))
                {
                    return Result.Failure<LoanCollectionPlan?>(LoanErrors.HasCollections);
                }

                return pendingCollections > 0
                    ? Result.Failure<LoanCollectionPlan?>(LoanErrors.HasPendingCollections)
                    : Result.Success<LoanCollectionPlan?>(null);

            case TransactionType.Reversal when original?.Type == TransactionType.Income:
                // D-7: a collection of a written-off loan is reversed only after the write-off itself is reversed
                // (R2-FIX-2 F-3: its own code); any other non-active status keeps Loan.NotActive.
                return loan.Status switch
                {
                    LoanStatus.Active or LoanStatus.Paid => Result.Success<LoanCollectionPlan?>(null),
                    LoanStatus.WrittenOff => Result.Failure<LoanCollectionPlan?>(LoanErrors.ReverseWriteOffFirst),
                    _ => Result.Failure<LoanCollectionPlan?>(LoanErrors.NotActive),
                };

            default:
                return Result.Failure<LoanCollectionPlan?>(LoanErrors.NotCollection);
        }
    }

    /// <summary>§3.2: oldest first (DueDate, SeqNo). More than the remaining balance → 409 <c>Loan.Overpaid</c>.</summary>
    public static Result<LoanCollectionPlan?> PlanCollection(LoanState state, decimal amount)
    {
        if (amount > state.Loan.Remaining)
        {
            return Result.Failure<LoanCollectionPlan?>(LoanErrors.Overpaid(state.Loan.Remaining));
        }

        var parts = new List<(Guid, decimal)>();
        decimal left = amount;
        foreach (LoanInstallment i in state.Installments.OrderBy(i => i.DueDate).ThenBy(i => i.SeqNo))
        {
            if (left <= 0)
            {
                break;
            }

            decimal applied = Math.Min(i.Open, left);
            if (applied > 0)
            {
                parts.Add((i.Id, applied));
                left -= applied;
            }
        }

        return left > 0
            ? Result.Failure<LoanCollectionPlan?>(LoanErrors.Overpaid(state.Loan.Remaining))
            : Result.Success<LoanCollectionPlan?>(new LoanCollectionPlan(parts));
    }

    /// <summary>The payout was approved: the schedule follows the execution date (D-R2-12), the loan becomes Active.</summary>
    public static void ApplyPayout(FinanceDbContext db, LoanState state)
    {
        AddSchedule(db, state);
        state.Loan.PayoutApproved().ThrowIfFailed();
    }

    private static void AddSchedule(FinanceDbContext db, LoanState state)
    {
        Loan loan = state.Loan;
        foreach ((int seqNo, DateOnly dueDate, decimal amount) in LoanScheduleBuilder.Build(
                     loan.ExecutionDate, loan.InstallmentCount, loan.InstallmentAmount, loan.LastInstallmentAmount))
        {
            LoanInstallment installment = LoanInstallment.Create(loan.Id, seqNo, dueDate, amount).ValueOrThrow();
            db.Add(installment);
            state.Installments.Add(installment);
        }
    }

    /// <summary>
    /// R2-FIX-1 (I-1): an opening loan's schedule (from its execution date, like a payout's) and its collected-so-far laid
    /// oldest first (DueDate, SeqNo) as opening allocations - no document, no money moved. The loan already carries the
    /// collected amount (<see cref="Loan.SetOpening"/>), so the loan check's "collected = Σ live allocations" holds.
    /// </summary>
    public static void LayOpening(FinanceDbContext db, LoanState state, DateTime nowUtc)
    {
        AddSchedule(db, state);
        decimal left = state.Loan.CollectedAmount;
        foreach (LoanInstallment installment in state.Installments.OrderBy(i => i.DueDate).ThenBy(i => i.SeqNo))
        {
            if (left <= 0)
            {
                break;
            }

            decimal applied = Math.Min(installment.Amount, left);
            installment.SetPaid(applied).ThrowIfFailed();
            LoanAllocation allocation = LoanAllocation.Opening(state.Loan.Id, installment.Id, applied, nowUtc).ValueOrThrow();
            db.Add(allocation);
            state.Live.Add(allocation);
            left -= applied;
        }
    }

    /// <summary>
    /// R2-FIX-1 (I-1, B5): an opening loan's figures are locked once a document touches it - a collection in any live state
    /// (Draft, PendingApproval, Approved, reversed or not: any non-opening allocation row, live or reversed, or a
    /// not-rejected/cancelled Income) or a write-off: a live record, or an old entry that still waits. Read after <see cref="LockAsync"/>.
    /// </summary>
    public static async Task<bool> OpeningLockedAsync(FinanceDbContext db, IFundContext fundContext, Guid loanId, CancellationToken ct) =>
        await db.LoanAllocations.AsNoTracking().ApplyFundScope(db, fundContext).AnyAsync(a => a.LoanId == loanId && !a.IsOpening, ct)
        || await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext).AnyAsync(t => t.LoanId == loanId && t.Type == TransactionType.Income
            && t.Status != TransactionStatus.Rejected && t.Status != TransactionStatus.Cancelled, ct)
        || await db.LoanWriteOffs.AsNoTracking().ApplyFundScope(db, fundContext)
            .AnyAsync(w => w.LoanId == loanId && !db.LoanWriteOffReversals.Any(r => r.WriteOffId == w.Id), ct)
        || await WriteOffDraftWaitingAsync(db, fundContext, loanId, ct);

    /// <summary>association_docs#140: a write-off entry (E5 on the loan) from before the one-step write-off that nobody has
    /// posted or cancelled yet. None is created any more.</summary>
    public static Task<bool> WriteOffDraftWaitingAsync(FinanceDbContext db, IFundContext fundContext, Guid loanId, CancellationToken ct) =>
        db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext).AnyAsync(e => e.LoanId == loanId && e.Template == EntryTemplate.Forgive
            && e.ReversalOfId == null && (e.Status == EntryStatus.Draft || e.Status == EntryStatus.Pending), ct);

    /// <summary>The latest day anything standing happened to the loan: an opening loan's as-of date, its payout, its live
    /// collections. A write-off dated before it would make the figures of the days between wrong. These are the loan's own
    /// dates: a write-off moves no cash, so no account's count or bank check closes a day for it (association_docs#140).</summary>
    public static async Task<DateOnly?> LastMovementAsync(FinanceDbContext db, IFundContext fundContext, Loan loan, CancellationToken ct)
    {
        DateOnly? document = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.LoanId == loan.Id && (t.Type == TransactionType.Expense || t.Type == TransactionType.Income)
                && t.Status == TransactionStatus.Approved && t.ReversedByTransactionId == null)
            .MaxAsync(t => (DateOnly?)t.Date, ct);
        return document is null || loan.OpeningAsOfDate > document ? loan.OpeningAsOfDate : document;
    }

    /// <summary>
    /// The write-off itself, under <see cref="LockAsync"/>: everything that remains is forgiven, the loan is WrittenOff, and
    /// the record keeps the amount, date, reason, file and who. The one writer of <c>fin.LoanWriteOffs</c>, for the one-step
    /// write-off and for an entry from before it alike. Cash, accounts and party accounts are not touched.
    /// </summary>
    public static Result<LoanWriteOff> ApplyWriteOff(
        FinanceDbContext db, LoanState state, DateOnly date, string reason, LoanWriteOffFile? file, Guid by, DateTime nowUtc, Guid? sourceEntryId = null)
    {
        Result<LoanWriteOff> record = LoanWriteOff.Create(state.Loan.Id, state.Loan.Remaining, date, reason, file, by, nowUtc, sourceEntryId);
        if (record.IsFailure)
        {
            return record;
        }

        Result writeOff = state.Loan.WriteOff(record.Value!.Amount);
        if (writeOff.IsFailure)
        {
            return writeOff.Error;
        }

        LoanWriteOff row = record.Value!;
        db.Add(row);
        return record;
    }

    /// <summary>Takes the loan's live write-off back, under <see cref="LockAsync"/>: the loan is what it was before it (only
    /// its status and its written-off amount had changed), and the reversal is a record of its own.</summary>
    public static async Task<Result> ReverseWriteOffAsync(
        FinanceDbContext db, IFundContext fundContext, LoanState state, Guid writeOffId, DateOnly date, string reason, Guid by, DateTime nowUtc, CancellationToken ct)
    {
        bool live = await db.LoanWriteOffs.AsNoTracking().ApplyFundScope(db, fundContext)
            .AnyAsync(w => w.Id == writeOffId && w.LoanId == state.Loan.Id && !db.LoanWriteOffReversals.Any(r => r.WriteOffId == w.Id), ct);
        if (!live)
        {
            return LoanErrors.InvalidTransition;
        }

        Result undo = state.Loan.UndoWriteOff();
        if (undo.IsFailure)
        {
            return undo;
        }

        Result<LoanWriteOffReversal> reversal = LoanWriteOffReversal.Create(writeOffId, date, reason, by, nowUtc);
        if (reversal.IsFailure)
        {
            return reversal.Error;
        }

        db.LoanWriteOffReversals.Add(reversal.Value!);
        return Result.Success();
    }

    /// <summary>
    /// R2-FIX-1 (I-1): removes an opening loan's schedule and opening allocations (before a re-lay on edit, or on cancel).
    /// A recorded BR-007 exception like <see cref="CancelPayout"/>: no money and no document ever touched these rows
    /// (<see cref="OpeningLockedAsync"/> is false); the loan row, its audit log and its cancel reason keep the history.
    /// </summary>
    public static async Task ClearOpeningAsync(FinanceDbContext db, IFundContext fundContext, LoanState state, CancellationToken ct)
    {
        List<LoanAllocation> all = await db.LoanAllocations.ApplyFundScope(db, fundContext).Where(a => a.LoanId == state.Loan.Id).ToListAsync(ct);
        db.RemoveRange(all);
        db.RemoveRange(state.Installments);
        state.Live.Clear();
        state.Installments.Clear();
    }

    public static void ApplyCollection(FinanceDbContext db, LoanState state, Guid transactionId, LoanCollectionPlan plan, DateTime nowUtc)
    {
        foreach ((Guid installmentId, decimal amount) in plan.Parts)
        {
            LoanInstallment installment = state.Installments.First(i => i.Id == installmentId);
            installment.SetPaid(installment.PaidAmount + amount).ThrowIfFailed();
            LoanAllocation allocation = LoanAllocation.Allocate(transactionId, state.Loan.Id, installmentId, amount, nowUtc).ValueOrThrow();
            db.Add(allocation);
            state.Live.Add(allocation);
        }

        state.Loan.AddCollected(plan.Parts.Sum(p => p.Amount)).ThrowIfFailed();
    }

    /// <summary>A collection's reversal was approved: its allocations stop counting, the installments and the collected
    /// total go back down, Paid → Active - then the remaining live allocations are re-packed (R2-FIX-1, I-2).</summary>
    public static async Task UnallocateAsync(
        FinanceDbContext db, IFundContext fundContext, LoanState state, Guid collectionId, Guid reversalId, DateTime nowUtc, CancellationToken ct)
    {
        Unallocate(state, collectionId, reversalId, nowUtc);
        await RepackAsync(db, fundContext, state, reversalId, nowUtc, ct);
    }

    private static void Unallocate(LoanState state, Guid collectionId, Guid reversalId, DateTime nowUtc)
    {
        decimal total = 0;
        foreach (LoanAllocation allocation in state.Live.Where(a => a.TransactionId == collectionId).ToList())
        {
            LoanInstallment installment = state.Installments.First(i => i.Id == allocation.InstallmentId);
            installment.SetPaid(installment.PaidAmount - allocation.Amount).ThrowIfFailed();
            allocation.Reverse(reversalId, nowUtc).ThrowIfFailed();
            state.Live.Remove(allocation);
            total += allocation.Amount;
        }

        if (total > 0)
        {
            state.Loan.RemoveCollected(total).ThrowIfFailed();
        }
    }

    /// <summary>R2-FIX-1 (I-2): after an un-allocation the installments are a filled prefix again - <see cref="LoanRepack"/>
    /// with the collection reversal as the cause. The approval times of the live collections are read here (the loan and
    /// its installments are already locked).</summary>
    private static async Task RepackAsync(FinanceDbContext db, IFundContext fundContext, LoanState state, Guid reversalId, DateTime nowUtc, CancellationToken ct)
    {
        Guid[] documents = [.. state.Live.Where(a => a.TransactionId is not null).Select(a => a.TransactionId!.Value).Distinct()];
        var order = (await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
                .Where(t => documents.Contains(t.Id))
                .Select(t => new { t.Id, t.ApprovedAtUtc, t.Number }).ToListAsync(ct))
            .ToDictionary(t => t.Id, t => (t.ApprovedAtUtc, t.Number));
        IReadOnlyList<LoanAllocation>? relaid = LoanRepack.Apply(state.Installments, state.Live, order, reversalId, nowUtc).ValueOrThrow();
        if (relaid is null)
        {
            return;
        }

        state.Live.Clear();
        foreach (LoanAllocation allocation in relaid)
        {
            db.Add(allocation);
            state.Live.Add(allocation);
        }
    }

    /// <summary>
    /// §3.1: the payout was reversed with no live collection - the schedule is removed and the loan is Cancelled «عكس الصرف».
    /// A recorded BR-007 exception: the installment rows are deleted (no money ever touched them; the payout document,
    /// its reversal and the audit log keep the history), like a Draft receipt line or an override reset.
    /// </summary>
    public static void CancelPayout(FinanceDbContext db, LoanState state)
    {
        db.RemoveRange(state.Installments);
        state.Installments.Clear();
        state.Loan.PayoutReversed("عكس الصرف").ThrowIfFailed();
    }

    /// <summary>The payout document was rejected or cancelled: the loan goes back to Draft and can be paid out again.</summary>
    public static async Task ReturnPayoutAsync(FinanceDbContext db, IFundContext fundContext, FinancialTransaction doc, CancellationToken ct)
    {
        if (doc.Type != TransactionType.Expense || doc.LoanId is not Guid loanId)
        {
            return;
        }

        LoanState? state = await LockAsync(db, fundContext, loanId, ct);
        if (state is not null && state.Loan.Status == LoanStatus.PayoutPending && state.Loan.PayoutTransactionId == doc.Id)
        {
            state.Loan.PayoutReturned().ThrowIfFailed();
        }
    }

    /// <summary>Σ PendingApproval collections of a loan - the overpay early warning counts them (§3.2 rule 3).</summary>
    public static async Task<decimal> PendingCollectionsAsync(FinanceDbContext db, IFundContext fundContext, Guid loanId, Guid? excludeId, CancellationToken ct) =>
        await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.LoanId == loanId && t.Type == TransactionType.Income && t.Status == TransactionStatus.PendingApproval && t.Id != excludeId)
            .SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;
}
