using BuildingBlocks.Persistence;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Infrastructure.Ledger;

/// <summary>One signed movement of one account: positive into it, negative out of it. <paramref name="FundId"/> is the fund
/// whose money moves - the document's (a transfer: each side its own), given by the caller, never read from the account.</summary>
internal sealed record Posting(
    Guid AccountId, Guid FundId, decimal Amount, LedgerEntryType EntryType, Guid? TransactionId, DateOnly Date, Guid? CategoryId);

/// <summary>
/// The only writer of <c>FinancialAccounts.Balance</c> and of <c>MoneyLedger</c> rows (D-FIN-10, the
/// <c>KitchenStockEngine</c> idea for money).
/// <list type="number">
/// <item><see cref="LockAccountsAsync"/> takes every touched account row in ONE statement, ordered by id
/// (<c>SELECT … ORDER BY "Id" FOR NO KEY UPDATE</c>, Postgres uuid order). With every lock taken up front in one global order, two
/// postings touching the same accounts in opposite directions (A→B and B→A) can never deadlock (R1/R10), whatever order the
/// updates then run in. <b>NO KEY</b>: a saved document's foreign key holds <c>FOR KEY SHARE</c> on its account until the
/// transaction ends, and a loan payout or a needs payment saves its document before it comes here. Under <c>FOR UPDATE</c> two
/// of them on one account each waited for the other's share (40P01). This lock lets the share through and still excludes every
/// other posting, reconciliation and edit of the account.</item>
/// <item><see cref="LockAccountForEditAsync"/> - the full <c>FOR UPDATE</c>, for <c>UpdateAccount</c> only.</item>
/// <item><see cref="PostAsync"/> takes the same locks again (re-entrant within one transaction - harmless), then runs one
/// conditional <c>UPDATE … SET "Balance" = "Balance" + d WHERE … AND "Balance" + d &gt;= 0 AND "IsActive"</c> per account:
/// the negative deltas first, then the positive ones (R1). On 0 rows it re-reads the account and returns
/// <c>Finance.AccountInactive</c> or <c>Finance.InsufficientBalance</c> (R5) before staging anything; otherwise it stages
/// one ledger row per posting, in the posting's own fund, saved by the caller's own <c>SaveChangesAsync</c>. While an account
/// belongs to one fund (D-FIN-9), a posting in another one is refused (<c>Finance.AccountFundChanged</c>): the callers check it
/// first; this is the backstop, on the row the engine reads anyway.</item>
/// <item><b>The fund check</b>, after the accounts are locked and the balances changed: the funds this posting takes money from are
/// locked, sorted by id (<c>FOR NO KEY UPDATE</c>, for the same reason as the accounts), and their movements added up with the
/// new ones. Below zero is <c>Finance.FundShort</c>. A fund the posting raises, or leaves as it was, is neither locked nor
/// checked: a fund already below zero can always be fed. Funds are the LAST lock of the global order; the row is read again
/// after the wait, so the sum has every committed movement.</item>
/// </list>
/// <para>
/// <b>No transaction of its own (S3).</b> Every command runs inside <c>DomainEventDispatchDecorator</c>'s transaction, which
/// rolls back on a failure <c>Result</c> (F0 #10): an earlier update of the same posting that already ran is undone with the
/// rest. <b>R6:</b> the raw update moves the account row's <c>xmin</c>, so a caller never modifies a tracked
/// <c>FinancialAccount</c> after calling this. <b>S2:</b> the global lock order is document row → sponsorship installments →
/// accounts; this engine is always last.
/// </para>
/// <para>
/// A non-handler helper that reads <c>FinancialAccounts</c>: every caller has already checked the fund scope of the document
/// or account it is posting, so the reads here carry a per-method AMS0002 suppression.
/// </para>
/// </summary>
internal static class MoneyLedgerEngine
{
#pragma warning disable AMS0002 // engine primitive - every caller already fund-scope-checked the accounts it posts to; see the class comment
    public static async Task LockAccountsAsync(FinanceDbContext db, IReadOnlyCollection<Guid> accountIds, CancellationToken ct)
    {
        Guid[] ids = [.. accountIds.Distinct()];
        if (ids.Length == 0)
        {
            return;
        }

        await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"FinancialAccounts\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR NO KEY UPDATE")
            .ToListAsync(ct);
    }
#pragma warning restore AMS0002

    /// <summary><c>FOR UPDATE</c> on one account whose fund may change (<c>UpdateAccount</c>). It also waits for every document
    /// being saved on the account (their foreign keys' share), so "nothing references it" stays true until the edit commits.
    /// Always the first lock of its transaction: it holds nothing a posting waits for, so the two can't deadlock.</summary>
    public static Task LockAccountForEditAsync(FinanceDbContext db, Guid accountId, CancellationToken ct) =>
        db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"FinancialAccounts\" WHERE \"Id\" = {accountId} FOR UPDATE")
            .ToListAsync(ct);

    /// <summary>For <c>SetMainAccount</c>, which holds the fund's main-box key: the box to mark and the one marked now, in the order
    /// and with the lock a posting takes.</summary>
    public static Task LockMainBoxAsync(FinanceDbContext db, Guid fundId, Guid accountId, CancellationToken ct) =>
        db.Database
            .SqlQuery<Guid>($"""
                SELECT "Id" AS "Value" FROM fin."FinancialAccounts"
                WHERE "Id" = {accountId} OR ("FundId" = {fundId} AND "IsMain") ORDER BY "Id" FOR NO KEY UPDATE
                """)
            .ToListAsync(ct);

#pragma warning disable AMS0002 // engine primitive - every caller already fund-scope-checked the accounts it posts to; see the class comment
    /// <param name="mayGoBelowZero">A count or bank difference: the money is already missing, so its fund takes it whatever it has.</param>
    public static async Task<Result> PostAsync(
        FinanceDbContext db, IReadOnlyList<Posting> postings, Guid postedBy, DateTime nowUtc, CancellationToken ct, bool mayGoBelowZero = false)
    {
        if (postings.Count == 0)
        {
            throw new ArgumentException("A posting list is never empty.", nameof(postings));
        }

        // FIN-FIX-1 (C7): a zero amount is a business failure, never a 500 from the money engine (upstream guards - submit's
        // AmountRequired, the reconciliation skipping a zero difference - make it unreachable today; this is the backstop).
        if (postings.Any(p => p.Amount == 0))
        {
            return Result.Failure(TransactionErrors.AmountRequired);
        }

        List<(Guid AccountId, decimal Delta)> deltas = [.. postings
            .GroupBy(p => p.AccountId)
            .Select(g => (g.Key, g.Sum(p => p.Amount)))];
        Guid[] accountIds = [.. deltas.Select(d => d.AccountId)];

        await LockAccountsAsync(db, accountIds, ct);

        Dictionary<Guid, Guid> fundOf = await db.FinancialAccounts.AsNoTracking()
            .Where(a => accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.FundId, ct);
        if (fundOf.Count != accountIds.Length)
        {
            return Result.Failure(FinanceErrors.AccountNotFound);
        }

        if (postings.Any(p => p.FundId != fundOf[p.AccountId]))
        {
            return Result.Failure(FinanceErrors.AccountFundChanged);
        }

        foreach ((Guid accountId, decimal delta) in deltas.Where(d => d.Delta < 0).Concat(deltas.Where(d => d.Delta > 0)))
        {
            int rows = await db.Database.ExecuteSqlAsync(
                $"UPDATE fin.\"FinancialAccounts\" SET \"Balance\" = \"Balance\" + {delta} WHERE \"Id\" = {accountId} AND \"Balance\" + {delta} >= 0 AND \"IsActive\"",
                ct);
            if (rows == 0)
            {
                bool active = await db.FinancialAccounts.AsNoTracking().Where(a => a.Id == accountId).Select(a => a.IsActive).FirstOrDefaultAsync(ct);
                return Result.Failure(active ? FinanceErrors.InsufficientBalance : FinanceErrors.AccountInactive);
            }
        }

        if (!mayGoBelowZero)
        {
            Result funds = await CheckFundsAsync(db, postings, ct);
            if (funds.IsFailure)
            {
                return funds;
            }
        }

        foreach (Posting p in postings)
        {
            db.MoneyLedger.Add(MoneyLedgerEntry.Record(
                p.AccountId, p.FundId, p.TransactionId, p.Amount, p.EntryType, p.Date, p.CategoryId, nowUtc, postedBy).ValueOrThrow());
        }

        return Result.Success();
    }

    private static async Task<Result> CheckFundsAsync(FinanceDbContext db, IReadOnlyList<Posting> postings, CancellationToken ct)
    {
        var lowered = postings.GroupBy(p => p.FundId)
            .Select(g => (FundId: g.Key, Delta: g.Sum(p => p.Amount)))
            .Where(f => f.Delta < 0).ToDictionary(f => f.FundId, f => f.Delta);
        if (lowered.Count == 0)
        {
            return Result.Success();
        }

        Guid[] ids = [.. lowered.Keys];
        await LockFundsAsync(db, ids, ct);
        Dictionary<Guid, decimal> has = await FundBalances.TotalsAsync(db.MoneyLedger.AsNoTracking().Where(e => ids.Contains(e.FundId)), ct);
        return lowered.Any(f => has.GetValueOrDefault(f.Key) + f.Value < 0) ? Result.Failure(FinanceErrors.FundShort) : Result.Success();
    }
#pragma warning restore AMS0002

    /// <summary>After every account lock of the transaction, and never before one.</summary>
    private static Task LockFundsAsync(FinanceDbContext db, Guid[] fundIds, CancellationToken ct) =>
        db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"Funds\" WHERE \"Id\" = ANY({fundIds}) ORDER BY \"Id\" FOR NO KEY UPDATE")
            .ToListAsync(ct);
}
