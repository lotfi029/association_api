using Finance.Domain.Enums;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Ledger;

/// <summary>What waits to post on one fund: the money in, the money out and the number of documents.</summary>
internal sealed record FundWaitingSum(decimal In, decimal Out, int Count);

/// <summary>
/// The documents that wait to post on a fund - Draft, or a PendingApproval left from before NOAPP - in one place: the funds list
/// shows them, a fund with one of them can't be stopped, and the fund check takes what they pay out off the balance.
/// <b>The caller gives gated documents</b> (<c>ApplyFundScope</c>), or says why not; one is on a fund when either of its sides is.
/// </summary>
internal static class FundWaiting
{
    public static IQueryable<FinancialTransaction> On(IQueryable<FinancialTransaction> documents, Guid[] fundIds) =>
        documents.Where(t => (t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval)
            && (fundIds.Contains(t.FundId) || t.ToFundId != null && fundIds.Contains(t.ToFundId.Value)));

    /// <summary>Per fund, one command whatever the number of funds. A fund nothing waits on is not in the answer. A transfer inside
    /// one fund is counted and moves nothing; a document with no amount yet counts with 0.</summary>
    public static async Task<Dictionary<Guid, FundWaitingSum>> SumsAsync(IQueryable<FinancialTransaction> documents, Guid[] fundIds, CancellationToken ct)
    {
        // A reversal carries its original's funds, amount and sign but not its type, so the original is joined for that.
        var groups = await (
            from t in On(documents, fundIds)
            join o in documents on t.ReversesTransactionId equals o.Id into originals
            from o in originals.DefaultIfEmpty()
            group t.Amount by new { t.FundId, t.ToFundId, t.Type, OriginalType = (TransactionType?)o.Type, t.AdjustmentSign } into g
            select new { g.Key, Amount = g.Sum(), Count = g.Count() }).ToListAsync(ct);

        Dictionary<Guid, FundWaitingSum> sums = [];
        void Add(Guid fundId, decimal effect, int count)
        {
            if (fundIds.Contains(fundId))
            {
                FundWaitingSum sum = sums.GetValueOrDefault(fundId) ?? new FundWaitingSum(0m, 0m, 0);
                sums[fundId] = new FundWaitingSum(sum.In + Math.Max(effect, 0m), sum.Out + Math.Max(-effect, 0m), sum.Count + count);
            }
        }

        foreach (var g in groups)
        {
            (int fund, int toFund) = TransactionPostings.FundSigns(g.Key.OriginalType ?? g.Key.Type, g.Key.AdjustmentSign);
            decimal amount = g.Key.Type == TransactionType.Reversal ? -g.Amount : g.Amount;
            if (g.Key.ToFundId is not Guid other)
            {
                Add(g.Key.FundId, fund * amount, g.Count);
            }
            else if (other == g.Key.FundId)
            {
                Add(other, 0m, g.Count);
            }
            else
            {
                Add(g.Key.FundId, fund * amount, g.Count);
                Add(other, toFund * amount, g.Count);
            }
        }

        return sums;
    }
}
