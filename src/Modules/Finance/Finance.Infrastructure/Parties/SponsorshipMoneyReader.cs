using Finance.Contracts.Parties;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Parties;

/// <summary><see cref="ISponsorshipMoneyReader"/>. Org-wide by design (the engine is org-wide); ids and amounts only.</summary>
internal sealed class SponsorshipMoneyReader(FinanceDbContext db) : ISponsorshipMoneyReader
{
#pragma warning disable AMS0002 // org-wide reads for the sponsorship engine (ids and amounts only, no fund scope by design)
    public async Task<IReadOnlyDictionary<Guid, decimal>> GetProgramMoneyAsync(IReadOnlyCollection<Guid> fundIds, CancellationToken ct)
    {
        Guid[] ids = [.. fundIds.Distinct()];
        Dictionary<Guid, decimal> posted = await db.MoneyLedger.AsNoTracking().Where(e => ids.Contains(e.FundId))
            .GroupBy(e => e.FundId).Select(g => new { g.Key, Sum = g.Sum(e => e.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        Dictionary<Guid, decimal> waiting = await db.FinancialTransactions.AsNoTracking()
            .Where(t => ids.Contains(t.FundId) && t.SourceSponsorshipDocumentId != null
                && (t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval))
            .GroupBy(t => t.FundId)
            .Select(g => new { g.Key, Sum = g.Sum(t => t.Type == TransactionType.Income ? t.Amount : -t.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        return ids.ToDictionary(id => id, id => posted.GetValueOrDefault(id) + waiting.GetValueOrDefault(id));
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // org-wide reads for the sponsorship engine (ids and amounts only, no fund scope by design)
    public async Task<IReadOnlyDictionary<Guid, SponsorshipDocumentState>> GetDocumentStatesAsync(
        IReadOnlyCollection<Guid> sourceIds, CancellationToken ct)
    {
        var result = sourceIds.Distinct().ToDictionary(id => id, _ => SponsorshipDocumentState.None);
        if (result.Count == 0)
        {
            return result;
        }

        var keys = result.Keys.ToList();
        var docs = await db.FinancialTransactions.AsNoTracking()
            .Where(t => t.SourceSponsorshipDocumentId != null && keys.Contains(t.SourceSponsorshipDocumentId.Value))
            .Select(t => new { Source = t.SourceSponsorshipDocumentId!.Value, t.Status, t.ReversedByTransactionId })
            .ToListAsync(ct);

        foreach (var d in docs)
        {
            result[d.Source] = d.ReversedByTransactionId is not null ? SponsorshipDocumentState.Reversed
                : d.Status switch
                {
                    TransactionStatus.Approved => SponsorshipDocumentState.Posted,
                    TransactionStatus.Rejected => SponsorshipDocumentState.Rejected,
                    TransactionStatus.Cancelled => SponsorshipDocumentState.Cancelled,
                    _ => SponsorshipDocumentState.Waiting,
                };
        }

        return result;
    }
#pragma warning restore AMS0002
}
