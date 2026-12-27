using Beneficiaries.Contracts;
using BuildingBlocks.Persistence;
using Finance.Contracts.Parties;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Parties;
using Finance.Domain.Transactions;
using Finance.Infrastructure.Ledger;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Infrastructure.Parties;

/// <summary>One planned party row - a pocket (account, fund, sponsorship) and its movement.</summary>
internal sealed record PartyRow(
    Guid AccountId, PartyType PartyType, Guid FundId, Guid? SponsorshipId, PartyDirection Direction, decimal Amount,
    PartyLedgerKind Kind, Guid? ForAccountId, Guid? OrderId)
{
    public decimal Signed => Direction == PartyDirection.In ? Amount : -Amount;

    /// <summary>Families are a statement only - outside the per-fund invariant (cash = sponsor + association).</summary>
    public bool CountsInFund => PartyType != PartyType.Family;
}

/// <summary>The specific party rows of one document, and the association account that takes the rest.
/// <paramref name="AssociationMissing"/>: what the association's own pockets lack for the lines charged to them (0 = nothing); the
/// approval may complete it from the general fund.</summary>
internal sealed record PartyPlan(IReadOnlyList<PartyRow> Rows, Guid AssociationAccountId, decimal AssociationMissing = 0m);

/// <summary>
/// PTY - the only writer of <c>fin.PartyLedger</c>. Two steps around the money engine, so the lock order stays
/// document → loan / entry → party pocket keys → accounts:
/// <list type="number">
/// <item><see cref="PlanAsync"/> (before <c>MoneyLedgerEngine.LockAccountsAsync</c>): builds the document's specific rows
/// (a reversal = the exact opposite of its original's sponsor, family and "charged for" association rows; else the
/// document's <c>TransactionPartyLines</c>; else the loan rule; else a sponsor's income = Donation into his pocket in the
/// fund; else a family payee = Received), opens every account it names, takes the pocket key (tag 0x5050) of every
/// non-family pocket it takes money out of and refuses with <c>Party.PocketInsufficient</c> when a sponsor's posted balance plus
/// the new rows would go below zero. The association's shortage is answered as a figure: the fund check decides.</item>
/// <item><see cref="Stage"/> (after <c>PostAsync</c>): per fund, whatever the cash moved that no sponsor row explains
/// belongs to the association (Q3: general money is the association's); stages every row.</item>
/// </list>
/// <para>PTY rule 10, in <see cref="PlanAsync"/>, for <b>new money</b> only (not a reversal, not a pocket move's own transfer):
/// a family is first resolved to its merge survivor (<c>ResolveSurvivingFamilyAsync</c>) - BEFORE the active check, since a
/// merged family is inactive - then a closed party account gives <c>Party.AccountClosed</c> and an inactive sponsor or
/// family <c>Party.Inactive</c> (a suspended family is only a warning, as before). A reversal is the only way to undo posted
/// money, so it is never refused for the party's state; it lands on the original's accounts (old rows stay where they
/// were) and reopens a closed one (<c>PartyAccount.Reopen</c>, under the account key, row locked before it is read).</para>
/// A non-handler helper reading <c>PartyLedger</c> / <c>PartyAccounts</c> for pockets of a document its caller already
/// fund-scoped: per-method AMS0002 suppressions, the <c>MoneyLedgerEngine</c> shape.
/// </summary>
internal static class PartyLedgerWriter
{
#pragma warning disable AMS0002 // engine primitive - the caller fund-scope-checked the document whose pockets are read; see the class comment
    public static async Task<Result<PartyPlan>> PlanAsync(
        FinanceDbContext db, FinancialTransaction doc, FinancialTransaction? original, ISupplierDirectory? suppliers,
        DateTime nowUtc, CancellationToken ct, IFamilyDirectory? families = null)
    {
        Guid general = await PartyAccounts.GeneralFundIdAsync(db, ct);
        PartyAccountRef association = await PartyAccounts.EnsureAsync(db, PartyType.Association, null, general, nowUtc, ct);
        List<PartyRow> rows = [];

        // Rule 10: new money is checked against the party's state; a reversal or a move's own transfer never is.
        bool newMoney = doc.Type != TransactionType.Reversal && doc.PartyMoveId is null;
        Dictionary<Guid, PartyAccountRef> named = [];
        // checkState = false: a loan collection repays an existing debt, so (like a reversal) it is never refused for the
        // family's state; its family is still resolved to the merge survivor.
        async Task<PartyAccountRef> Open(PartyType type, Guid? partyId, bool checkState = true)
        {
            Guid? id = type == PartyType.Family && newMoney ? await SurvivorAsync(families, partyId, ct) : partyId;
            PartyAccountRef account = await AccountForAsync(db, type, id, general, association, nowUtc, ct);
            if (checkState && account.PartyType != PartyType.Association)
            {
                named[account.Id] = account;
            }

            return account;
        }

        if (doc.Type == TransactionType.Reversal && original is not null)
        {
            var originals = await db.PartyLedger.AsNoTracking()
                .Where(e => e.TransactionId == original.Id)
                .Join(db.PartyAccounts, e => e.PartyAccountId, a => a.Id, (e, a) => new { Entry = e, a.PartyType })
                .OrderBy(x => x.Entry.Id)
                .ToListAsync(ct);
            foreach (var o in originals)
            {
                if (o.PartyType == PartyType.Association && o.Entry.ForPartyAccountId is null)
                {
                    continue; // the plain association share is re-derived as the remainder in Stage
                }

                rows.Add(new PartyRow(
                    o.Entry.PartyAccountId, o.PartyType, o.Entry.FundId, o.Entry.SponsorshipId,
                    o.Entry.Direction == PartyDirection.In ? PartyDirection.Out : PartyDirection.In, o.Entry.Amount,
                    PartyLedgerKind.Reversal, o.Entry.ForPartyAccountId, o.Entry.OrderId));
            }
        }
        else if (doc.Type != TransactionType.Reversal)
        {
            List<TransactionPartyLine> lines = await db.TransactionPartyLines.AsNoTracking()
                .Where(l => l.TransactionId == doc.Id).OrderBy(l => l.Id).ToListAsync(ct);
            if (lines.Count > 0)
            {
                foreach (TransactionPartyLine line in lines)
                {
                    PartyAccountRef account = await Open(line.PartyType, line.PartyId);
                    Guid? forAccount = line.ForPartyType is PartyType forType
                        ? (await Open(forType, line.ForPartyId)).Id
                        : null;
                    rows.Add(new PartyRow(
                        account.Id, line.PartyType, line.FundId, line.SponsorshipId, line.Direction, line.Amount, line.Kind,
                        forAccount, line.OrderId));
                }
            }
            else if (doc.LoanId is Guid loanId)
            {
                Guid? familyId = await db.Loans.AsNoTracking().Where(l => l.Id == loanId)
                    .Join(db.Borrowers, l => l.BorrowerId, b => b.Id, (l, b) => b.FamilyId)
                    .FirstOrDefaultAsync(ct);
                if (familyId is Guid family)
                {
                    PartyAccountRef account = await Open(PartyType.Family, family, checkState: doc.Type == TransactionType.Expense);
                    rows.Add(doc.Type == TransactionType.Expense
                        ? new PartyRow(account.Id, PartyType.Family, doc.FundId, null, PartyDirection.In, doc.Amount, PartyLedgerKind.Loan, null, null)
                        : new PartyRow(account.Id, PartyType.Family, doc.FundId, null, PartyDirection.Out, doc.Amount, PartyLedgerKind.LoanRepaid, null, null));
                }
            }
            else if (doc.Type == TransactionType.Income && doc.SourceSupplierId is Guid supplierId)
            {
                if (suppliers is null)
                {
                    throw new InvalidOperationException("A supplier-sourced income is posted only by a caller that passes the supplier directory.");
                }

                SupplierRef? supplier = (await suppliers.GetAsync([supplierId], ct)).FirstOrDefault();
                if (supplier is not null && supplier.Allows(SupplierFeatures.Sponsorship))
                {
                    PartyAccountRef account = await Open(PartyType.Sponsor, supplierId);
                    rows.Add(new PartyRow(account.Id, PartyType.Sponsor, doc.FundId, null, PartyDirection.In, doc.Amount, PartyLedgerKind.Donation, null, null));
                }
            }
            else if (doc.Type == TransactionType.Expense && doc.PayeeFamilyId is Guid payee)
            {
                PartyAccountRef account = await Open(PartyType.Family, payee);
                rows.Add(new PartyRow(account.Id, PartyType.Family, doc.FundId, null, PartyDirection.In, doc.Amount, PartyLedgerKind.Received, null, null));
            }
        }

        if (newMoney)
        {
            Result state = await CheckStateAsync(named.Values, suppliers, families, ct);
            if (state.IsFailure)
            {
                return Result.Failure<PartyPlan>(state.Error);
            }
        }
        else if (doc.Type == TransactionType.Reversal)
        {
            await ReopenClosedAsync(db, [.. rows.Select(r => r.AccountId).Distinct()], ct);
        }

        // A pocket that gives money is locked and checked; families are a statement and may show what they owe.
        var outPockets = rows
            .Where(r => r.CountsInFund && r.Direction == PartyDirection.Out)
            .Select(r => (r.AccountId, r.FundId, r.SponsorshipId))
            .Distinct()
            .ToList();
        decimal associationMissing = 0m;
        if (outPockets.Count > 0)
        {
            await AdvisoryLock.AcquireXactAsync(db, outPockets.Select(p => PartyLocks.PocketKey(p.AccountId, p.FundId)), ct);
            foreach ((Guid accountId, Guid fundId, Guid? sponsorshipId) in outPockets)
            {
                decimal posted = await db.PartyLedger.AsNoTracking()
                    .Where(e => e.PartyAccountId == accountId && e.FundId == fundId && e.SponsorshipId == sponsorshipId)
                    .SumAsync(e => e.Direction == PartyDirection.In ? e.Amount : -e.Amount, ct);
                decimal planned = rows
                    .Where(r => r.AccountId == accountId && r.FundId == fundId && r.SponsorshipId == sponsorshipId)
                    .Sum(r => r.Signed);
                if (posted + planned >= 0)
                {
                    continue;
                }

                if (accountId != association.Id)
                {
                    return Result.Failure<PartyPlan>(PartyErrors.PocketInsufficient);
                }

                associationMissing += -planned - Math.Max(posted, 0m);
            }
        }

        return Result.Success(new PartyPlan(rows, association.Id, associationMissing));
    }

    /// <summary>Rule 10, read only (opens no account): would posting this document's planned party lines be refused for a
    /// party's state (closed account, inactive sponsor or family after merge resolution)? <c>ISponsorshipPosting</c> asks
    /// this BEFORE approving, so an SPN document of an inactive party stays a Draft instead of failing the whole confirm.</summary>
    public static async Task<Result> CheckPlannedLinesAsync(
        FinanceDbContext db, Guid transactionId, ISupplierDirectory suppliers, IFamilyDirectory families, CancellationToken ct)
    {
        var lines = await db.TransactionPartyLines.AsNoTracking()
            .Where(l => l.TransactionId == transactionId && l.PartyType != PartyType.Association && l.PartyId != null)
            .Select(l => new { l.PartyType, l.PartyId })
            .Distinct()
            .ToListAsync(ct);
        List<(PartyType Type, Guid Id)> parties = [];
        foreach (var line in lines)
        {
            Guid id = line.PartyType == PartyType.Family
                ? (await SurvivorAsync(families, line.PartyId, ct))!.Value
                : line.PartyId!.Value;
            parties.Add((line.PartyType, id));
        }

        Guid[] ids = [.. parties.Select(p => p.Id).Distinct()];
        var statuses = await db.PartyAccounts.AsNoTracking()
            .Where(a => a.PartyId != null && ids.Contains(a.PartyId.Value))
            .Select(a => new { a.PartyType, a.PartyId, a.Status })
            .ToListAsync(ct);
        List<PartyAccountRef> refs = [.. parties.Distinct().Select(p => new PartyAccountRef(
            Guid.Empty, p.Type, p.Id, Guid.Empty,
            statuses.FirstOrDefault(s => s.PartyType == p.Type && s.PartyId == p.Id)?.Status ?? PartyStatus.Active))];
        return await CheckStateAsync(refs, suppliers, families, ct);
    }

    /// <summary>Rule 10 (merge): the family new money is attributed to - the surviving family of a merge chain.</summary>
    private static async Task<Guid?> SurvivorAsync(IFamilyDirectory? families, Guid? familyId, CancellationToken ct)
    {
        if (familyId is not Guid id)
        {
            return null;
        }

        return families is null
            ? throw new InvalidOperationException("A document with family party rows is posted only by a caller that passes the family directory.")
            : await families.ResolveSurvivingFamilyAsync(id, ct);
    }

    /// <summary>Rule 10: no new money for a closed account (<c>Party.AccountClosed</c>) or an inactive sponsor or family
    /// (<c>Party.Inactive</c>). Families are already resolved to their merge survivor.</summary>
    private static async Task<Result> CheckStateAsync(
        IReadOnlyCollection<PartyAccountRef> accounts, ISupplierDirectory? suppliers, IFamilyDirectory? families, CancellationToken ct)
    {
        if (accounts.Any(a => a.Status == PartyStatus.Closed))
        {
            return PartyErrors.AccountClosed;
        }

        Guid[] sponsors = [.. accounts.Where(a => a.PartyType == PartyType.Sponsor && a.PartyId is not null).Select(a => a.PartyId!.Value)];
        if (sponsors.Length > 0)
        {
            if (suppliers is null)
            {
                throw new InvalidOperationException("A document with sponsor party rows is posted only by a caller that passes the supplier directory.");
            }

            if ((await suppliers.GetAsync(sponsors, ct)).Any(s => !s.IsActive))
            {
                return PartyErrors.Inactive;
            }
        }

        Guid[] familyIds = [.. accounts.Where(a => a.PartyType == PartyType.Family && a.PartyId is not null).Select(a => a.PartyId!.Value)];
        if (familyIds.Length > 0)
        {
            if (families is null)
            {
                throw new InvalidOperationException("A document with family party rows is posted only by a caller that passes the family directory.");
            }

            if ((await families.GetAsync(familyIds, ct)).Any(f => !f.IsActive))
            {
                return PartyErrors.Inactive;
            }
        }

        return Result.Success();
    }

    /// <summary>Rule 10: a reversal that lands on a closed account reopens it. Account keys (sorted) first, then the row lock,
    /// then the tracked read (the lock-read rule); <see cref="PartyAccount.Reopen"/> is audited (IAuditable).</summary>
    private static async Task ReopenClosedAsync(FinanceDbContext db, IReadOnlyCollection<Guid> accountIds, CancellationToken ct)
    {
        if (accountIds.Count == 0)
        {
            return;
        }

        var closed = await db.PartyAccounts.AsNoTracking()
            .Where(a => accountIds.Contains(a.Id) && a.Status == PartyStatus.Closed)
            .Select(a => new { a.Id, a.PartyType, a.PartyId })
            .ToListAsync(ct);
        if (closed.Count == 0)
        {
            return;
        }

        await AdvisoryLock.AcquireXactAsync(db, closed.Select(a => PartyLocks.AccountKey((byte)a.PartyType, a.PartyId)).Order(), ct);
        foreach (Guid id in closed.Select(a => a.Id).Order())
        {
            await db.Database
                .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"PartyAccounts\" WHERE \"Id\" = {id} FOR UPDATE")
                .ToListAsync(ct);
            PartyAccount account = await db.PartyAccounts.FirstAsync(a => a.Id == id, ct);
            account.Reopen().ThrowIfFailed();
        }
    }
#pragma warning restore AMS0002

    /// <summary>Stages the plan's rows plus, per fund, the association's share of what the cash moved.</summary>
    public static void Stage(
        FinanceDbContext db, PartyPlan plan, IReadOnlyList<Posting> postings, FinancialTransaction doc, Guid postedBy,
        DateTime nowUtc)
    {
        foreach (PartyRow row in plan.Rows)
        {
            Add(db, row.AccountId, row.FundId, row.SponsorshipId, row.Direction, row.Amount, doc.Date, row.Kind, doc.Id,
                row.OrderId, row.ForAccountId, doc.PartyMoveId, postedBy, nowUtc);
        }

        foreach (IGrouping<Guid, Posting> fund in postings.GroupBy(p => p.FundId))
        {
            decimal remainder = fund.Sum(p => p.Amount)
                - plan.Rows.Where(r => r.CountsInFund && r.FundId == fund.Key).Sum(r => r.Signed);
            if (remainder == 0)
            {
                continue;
            }

            PartyDirection direction = remainder > 0 ? PartyDirection.In : PartyDirection.Out;
            PartyLedgerKind kind = doc.Type == TransactionType.Reversal ? PartyLedgerKind.Reversal
                : direction == PartyDirection.In ? PartyLedgerKind.GeneralIncome : PartyLedgerKind.Spending;
            Add(db, plan.AssociationAccountId, fund.Key, null, direction, Math.Abs(remainder), doc.Date, kind, doc.Id, null, null,
                doc.PartyMoveId, postedBy, nowUtc);
        }
    }

    /// <summary>PTY phase 4 - a same-fund pocket move: two rows (Out of one pocket, In to the other) sharing the move id, no
    /// document, no cash (the per-fund invariant holds: their sum is zero). The caller took the pocket key and checked the
    /// available balance.</summary>
    public static void StageMove(
        FinanceDbContext db, Guid accountId, Guid fundId, Guid? fromSponsorshipId, Guid? toSponsorshipId, decimal amount, DateOnly date,
        Guid moveId, Guid postedBy, DateTime nowUtc)
    {
        Add(db, accountId, fundId, fromSponsorshipId, PartyDirection.Out, amount, date, PartyLedgerKind.Move, null, null, null, moveId, postedBy, nowUtc);
        Add(db, accountId, fundId, toSponsorshipId, PartyDirection.In, amount, date, PartyLedgerKind.Move, null, null, null, moveId, postedBy, nowUtc);
    }

    /// <summary>An account's opening balance (or a change to it) is the association's money in that fund.</summary>
    public static async Task StageOpeningAsync(
        FinanceDbContext db, Guid fundId, decimal delta, DateOnly date, Guid? postedBy, DateTime nowUtc, CancellationToken ct)
    {
        if (delta == 0)
        {
            return;
        }

        Guid general = await PartyAccounts.GeneralFundIdAsync(db, ct);
        PartyAccountRef association = await PartyAccounts.EnsureAsync(db, PartyType.Association, null, general, nowUtc, ct);
        PartyDirection direction = delta > 0 ? PartyDirection.In : PartyDirection.Out;
        Add(db, association.Id, fundId, null, direction, Math.Abs(delta), date,
            direction == PartyDirection.In ? PartyLedgerKind.GeneralIncome : PartyLedgerKind.Spending, null, null, null, null, postedBy, nowUtc);
    }

    private static Task<PartyAccountRef> AccountForAsync(
        FinanceDbContext db, PartyType type, Guid? partyId, Guid general, PartyAccountRef association, DateTime nowUtc, CancellationToken ct) =>
        type == PartyType.Association ? Task.FromResult(association) : PartyAccounts.EnsureAsync(db, type, partyId, general, nowUtc, ct);

#pragma warning disable AMS0002 // stages a row for a document or account the caller already fund-scope-checked
    private static void Add(
        FinanceDbContext db, Guid accountId, Guid fundId, Guid? sponsorshipId, PartyDirection direction, decimal amount, DateOnly date,
        PartyLedgerKind kind, Guid? transactionId, Guid? orderId, Guid? forAccountId, Guid? moveId, Guid? postedBy, DateTime nowUtc) =>
        db.PartyLedger.Add(PartyLedgerEntry.Record(
            accountId, fundId, sponsorshipId, direction, amount, date, kind, transactionId, orderId, forAccountId, moveId, postedBy, nowUtc)
            .ValueOrThrow());
#pragma warning restore AMS0002
}
