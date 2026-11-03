using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>RD2 (P4/S2): the active-sponsorship count per family for the families list - org-wide by design, counts only
/// (no amount, no number, no fund leaves Finance).</summary>
internal sealed class FinanceFamilySponsorshipReader(FinanceDbContext db) : IFamilySponsorshipReader
{
#pragma warning disable AMS0002 // RD2 (S2): the families list's sponsorship count - org-wide by design, counts only.
    public async Task<IReadOnlyDictionary<Guid, int>> CountActiveAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        if (familyIds.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        Guid[] ids = [.. familyIds];
        return await db.Sponsorships.AsNoTracking()
            .Where(s => s.Status == SponsorshipStatus.Active && ids.Contains(s.FamilyId))
            .GroupBy(s => s.FamilyId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
    }

    public async Task<IReadOnlyList<Guid>> ActiveFamilyIdsAsync(CancellationToken ct = default) =>
        await db.Sponsorships.AsNoTracking()
            .Where(s => s.Status == SponsorshipStatus.Active)
            .Select(s => s.FamilyId).Distinct().ToListAsync(ct);
#pragma warning restore AMS0002
}
