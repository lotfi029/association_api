using Finance.Contracts.Parties;
using Finance.Domain.Enums;
using Finance.Domain.Parties;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Parties;

/// <summary>PTY phase 2: <see cref="IPartyBalanceReader"/> - posted party money for the sponsorship engine. Org-wide by design
/// (the engine is org-wide); ids and amounts only.</summary>
internal sealed class PartyBalanceReader(FinanceDbContext db) : IPartyBalanceReader
{
#pragma warning disable AMS0002 // org-wide reads for the sponsorship engine (ids and amounts only, no fund scope by design)
    public async Task<IReadOnlyList<SponsorPartyAccount>> GetSponsorAccountsAsync(
        IReadOnlyCollection<Guid> supplierIds, CancellationToken ct)
    {
        if (supplierIds.Count == 0)
        {
            return [];
        }

        var rows = await db.PartyAccounts.AsNoTracking()
            .Where(a => a.PartyType == PartyType.Sponsor && a.PartyId != null && supplierIds.Contains(a.PartyId.Value))
            .Select(a => new { SupplierId = a.PartyId!.Value, a.Id, Closed = a.Status == PartyStatus.Closed })
            .ToListAsync(ct);

        return rows.Select(r => new SponsorPartyAccount(r.SupplierId, r.Id, r.Closed)).ToList();
    }

    public Task<Guid?> GetAssociationAccountIdAsync(CancellationToken ct) =>
        db.PartyAccounts.AsNoTracking()
            .Where(a => a.PartyType == PartyType.Association)
            .Select(a => (Guid?)a.Id)
            .FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<PartyPocketBalance>> GetPocketsAsync(
        Guid fundId, IReadOnlyCollection<Guid> accountIds, CancellationToken ct)
    {
        if (accountIds.Count == 0)
        {
            return [];
        }

        var rows = await db.PartyLedger.AsNoTracking()
            .Where(e => e.FundId == fundId && accountIds.Contains(e.PartyAccountId))
            .GroupBy(e => new { e.PartyAccountId, e.SponsorshipId })
            .Select(g => new
            {
                g.Key.PartyAccountId,
                g.Key.SponsorshipId,
                Posted = g.Sum(e => e.Direction == PartyDirection.In ? e.Amount : -e.Amount),
            })
            .ToListAsync(ct);

        return rows.Where(r => r.Posted != 0)
            .Select(r => new PartyPocketBalance(r.PartyAccountId, r.SponsorshipId, r.Posted))
            .ToList();
    }

    public async Task<IReadOnlyDictionary<(Guid AccountId, Guid SponsorshipId), decimal>> GetSpendLimitsAsync(
        Guid fundId, IReadOnlyCollection<Guid> accountIds, CancellationToken ct)
    {
        if (accountIds.Count == 0)
        {
            return new Dictionary<(Guid, Guid), decimal>();
        }

        var rows = await db.PartyPocketLimits.AsNoTracking()
            .Where(l => l.IsActive && l.FundId == fundId && accountIds.Contains(l.PartyAccountId))
            .Select(l => new { l.PartyAccountId, l.SponsorshipId, l.SpendLimit })
            .ToListAsync(ct);

        return rows.ToDictionary(r => (r.PartyAccountId, r.SponsorshipId), r => r.SpendLimit);
    }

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
