using BuildingBlocks.Persistence;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Infrastructure.Ledger;

/// <summary>One signed movement of one account: positive into it, negative out of it.</summary>
internal sealed record Posting(
    Guid AccountId, decimal Amount, LedgerEntryType EntryType, Guid? TransactionId, DateOnly Date, Guid? CategoryId, Guid? KitchenId);

/// <summary>
/// The only writer of <c>FinancialAccounts.Balance</c> and of <c>MoneyLedger</c> rows (D-FIN-10, the
/// <c>KitchenStockEngine</c> idea for money).
/// <list type="number">
/// <item><see cref="LockAccountsAsync"/> takes every touched account row in ONE statement, ordered by id
/// (<c>SELECT … ORDER BY "Id" FOR UPDATE</c>, Postgres uuid order). With every lock taken up front in one global order, two
/// postings touching the same accounts in opposite directions (A→B and B→A) can never deadlock (R1/R10), whatever order the
/// updates then run in.</item>
/// <item><see cref="PostAsync"/> takes the same locks again (re-entrant within one transaction - harmless), then runs one
/// conditional <c>UPDATE … SET "Balance" = "Balance" + d WHERE … AND "Balance" + d &gt;= 0 AND "IsActive"</c> per account:
/// the negative deltas first, then the positive ones (R1). On 0 rows it re-reads the account and returns
/// <c>Finance.AccountInactive</c> or <c>Finance.InsufficientBalance</c> (R5) before staging anything; otherwise it stages
/// one ledger row per posting, saved by the caller's own <c>SaveChangesAsync</c>.</item>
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
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"FinancialAccounts\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(ct);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // engine primitive - every caller already fund-scope-checked the accounts it posts to; see the class comment
    public static async Task<Result> PostAsync(
        FinanceDbContext db, IReadOnlyList<Posting> postings, Guid postedBy, DateTime nowUtc, CancellationToken ct)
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

        foreach ((Guid accountId, decimal delta) in deltas.Where(d => d.Delta < 0).Concat(deltas.Where(d => d.Delta > 0)))
        {
            int rows = await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE fin.\"FinancialAccounts\" SET \"Balance\" = \"Balance\" + {delta} WHERE \"Id\" = {accountId} AND \"Balance\" + {delta} >= 0 AND \"IsActive\"",
                ct);
            if (rows == 0)
            {
                bool active = await db.FinancialAccounts.AsNoTracking().Where(a => a.Id == accountId).Select(a => a.IsActive).FirstOrDefaultAsync(ct);
                return Result.Failure(active ? FinanceErrors.InsufficientBalance : FinanceErrors.AccountInactive);
            }
        }

        foreach (Posting p in postings)
        {
            db.MoneyLedger.Add(MoneyLedgerEntry.Record(
                p.AccountId, fundOf[p.AccountId], p.TransactionId, p.Amount, p.EntryType, p.Date, p.CategoryId, p.KitchenId, nowUtc, postedBy).ValueOrThrow());
        }

        return Result.Success();
    }
#pragma warning restore AMS0002
}
