using Finance.Contracts;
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
/// the account lock; the loan cancel takes the payout document first, then this; the write-off approval takes its entry
/// first, then this. None takes the loan before a document, so no two paths wait on each other in reverse.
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
    public static Result<LoanCollectionPlan?> CheckApproval(LoanState state, FinancialTransaction doc, FinancialTransaction? original)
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

                return PlanCollection(state, doc.Amount);

            case TransactionType.Reversal when original?.Type == TransactionType.Expense:
                // §3.1: a payout reversal needs no live collection (reverse them first); the reversal stays Pending.
                return state.Live.Count > 0 || loan.CollectedAmount > 0 || loan.Status is not (LoanStatus.Active or LoanStatus.Paid)
                    ? Result.Failure<LoanCollectionPlan?>(LoanErrors.HasCollections)
                    : Result.Success<LoanCollectionPlan?>(null);

            case TransactionType.Reversal when original?.Type == TransactionType.Income:
                // D-7: a collection of a written-off loan is reversed only after the write-off itself is reversed.
                return loan.Status is LoanStatus.Active or LoanStatus.Paid
                    ? Result.Success<LoanCollectionPlan?>(null)
                    : Result.Failure<LoanCollectionPlan?>(LoanErrors.NotActive);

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
        Loan loan = state.Loan;
        foreach ((int seqNo, DateOnly dueDate, decimal amount) in LoanScheduleBuilder.Build(
                     loan.ExecutionDate, loan.InstallmentCount, loan.InstallmentAmount, loan.LastInstallmentAmount))
        {
            var installment = LoanInstallment.Create(loan.Id, seqNo, dueDate, amount);
            db.Add(installment);
            state.Installments.Add(installment);
        }

        loan.PayoutApproved();
    }

    public static void ApplyCollection(FinanceDbContext db, LoanState state, Guid transactionId, LoanCollectionPlan plan, DateTime nowUtc)
    {
        foreach ((Guid installmentId, decimal amount) in plan.Parts)
        {
            LoanInstallment installment = state.Installments.First(i => i.Id == installmentId);
            installment.SetPaid(installment.PaidAmount + amount);
            var allocation = LoanAllocation.Allocate(transactionId, state.Loan.Id, installmentId, amount, nowUtc);
            db.Add(allocation);
            state.Live.Add(allocation);
        }

        state.Loan.AddCollected(plan.Parts.Sum(p => p.Amount));
    }

    /// <summary>A collection's reversal was approved: its allocations stop counting, the installments and the collected
    /// total go back down, Paid → Active.</summary>
    public static void Unallocate(LoanState state, Guid collectionId, Guid reversalId, DateTime nowUtc)
    {
        decimal total = 0;
        foreach (LoanAllocation allocation in state.Live.Where(a => a.TransactionId == collectionId).ToList())
        {
            LoanInstallment installment = state.Installments.First(i => i.Id == allocation.InstallmentId);
            installment.SetPaid(installment.PaidAmount - allocation.Amount);
            allocation.Reverse(reversalId, nowUtc);
            state.Live.Remove(allocation);
            total += allocation.Amount;
        }

        if (total > 0)
        {
            state.Loan.RemoveCollected(total);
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
        state.Loan.PayoutReversed("عكس الصرف");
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
            state.Loan.PayoutReturned();
        }
    }

    /// <summary>Σ PendingApproval collections of a loan - the overpay early warning counts them (§3.2 rule 3).</summary>
    public static async Task<decimal> PendingCollectionsAsync(FinanceDbContext db, IFundContext fundContext, Guid loanId, Guid? excludeId, CancellationToken ct) =>
        await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.LoanId == loanId && t.Type == TransactionType.Income && t.Status == TransactionStatus.PendingApproval && t.Id != excludeId)
            .SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;
}
