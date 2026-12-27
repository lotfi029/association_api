using Finance.Domain.Enums;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Microsoft.EntityFrameworkCore;

namespace Finance.Application.Features.Accounts;

/// <summary>FRD-A3: the figures an account shows beside its balance - its last approved reconciliation and the money its
/// waiting documents would move. A fixed number of queries for any number of accounts, never one per account. Both are
/// figures of the whole account, whatever the caller's funds: every caller passes only accounts it read in scope.</summary>
internal static class AccountFigures
{
    /// <summary>The <c>AsOfDate</c> of each account's latest Approved reconciliation (absent: never reconciled). The one rule
    /// behind the list, the account window and the dashboard's «not reconciled» block.</summary>
    public static async Task<Dictionary<Guid, DateOnly>> LastReconciledAsync(
        FinanceDbContext db, IReadOnlyCollection<Guid> accountIds, CancellationToken ct)
    {
        Guid[] ids = [.. accountIds.Distinct()];
        if (ids.Length == 0)
        {
            return [];
        }

        var rows = await WholeAccount.Reconciliations(db, ids)
            .Where(r => r.Status == ReconciliationStatus.Approved)
            .GroupBy(r => r.AccountId)
            .Select(g => new { AccountId = g.Key, AsOf = g.Max(r => r.AsOfDate) })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.AccountId, r => r.AsOf);
    }

#pragma warning disable AMS0002 // sums only, on accounts the caller already scope-checked: another fund's waiting document must still count
    /// <summary>Per account, what its waiting documents would bring in and take out once posted. Waiting = Draft, or a
    /// PendingApproval left from before NOAPP (it can still be posted). Direction comes from
    /// <see cref="TransactionPostings.For"/>: a positive leg is in, a negative leg is out, so transfers, adjustments and
    /// reversals need no second rule (a reversal carries its original's accounts, <c>NewReversal</c>, so the three account
    /// columns find it too). A document whose accounts are not all set yet is skipped, and so is a transfer between
    /// funds: it changes no account's balance.</summary>
    public static async Task<Dictionary<Guid, (decimal In, decimal Out)>> PendingAsync(
        FinanceDbContext db, IReadOnlyCollection<Guid> accountIds, CancellationToken ct)
    {
        Guid[] ids = [.. accountIds.Distinct()];
        if (ids.Length == 0)
        {
            return [];
        }

        List<FinancialTransaction> docs = await db.FinancialTransactions.AsNoTracking()
            .Where(t => t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval)
            .Where(t => t.AccountId != null && ids.Contains(t.AccountId.Value)
                || t.FromAccountId != null && ids.Contains(t.FromAccountId.Value)
                || t.ToAccountId != null && ids.Contains(t.ToAccountId.Value))
            .ToListAsync(ct);
        Guid[] originalIds = [.. docs.Where(t => t.Type == TransactionType.Reversal).Select(t => t.ReversesTransactionId).OfType<Guid>().Distinct()];
        Dictionary<Guid, FinancialTransaction> originals = originalIds.Length == 0 ? []
            : await db.FinancialTransactions.AsNoTracking().Where(o => originalIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct);

        HashSet<Guid> wanted = [.. ids];
        Dictionary<Guid, (decimal In, decimal Out)> sums = [];
        foreach (FinancialTransaction t in docs)
        {
            FinancialTransaction? original = t.ReversesTransactionId is Guid r && originals.TryGetValue(r, out FinancialTransaction? o) ? o : null;
            if (!TransactionPostings.HasAccounts(t, original))
            {
                continue;
            }

            foreach (Posting p in TransactionPostings.For(t, original).Where(p => wanted.Contains(p.AccountId)
                && p.EntryType is not (LedgerEntryType.FundOut or LedgerEntryType.FundIn)))
            {
                (decimal inSum, decimal outSum) = sums.GetValueOrDefault(p.AccountId);
                sums[p.AccountId] = p.Amount >= 0 ? (inSum + p.Amount, outSum) : (inSum, outSum - p.Amount);
            }
        }

        return sums;
    }
#pragma warning restore AMS0002
}
