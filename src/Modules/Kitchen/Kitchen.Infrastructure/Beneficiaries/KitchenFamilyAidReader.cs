using Beneficiaries.Contracts;
using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Beneficiaries;

/// <summary>The last meal distribution delivered to each family.</summary>
internal sealed class KitchenFamilyAidReader(KitchenDbContext db) : IFamilyAidReader
{
    public async Task<IReadOnlyDictionary<Guid, DateOnly>> LastAidAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. familyIds];
        return await db.MealDistributionLines
            .Where(l => l.FamilyId != null && ids.Contains(l.FamilyId.Value) && (l.DeliveredQty == null || l.DeliveredQty > 0))
            .Join(db.MealDistributions.Where(d => d.Status == MealDistributionStatus.Delivered), l => l.DistributionId, d => d.Id,
                (l, d) => new { FamilyId = l.FamilyId!.Value, On = d.ActualDate ?? d.PlannedDate })
            .GroupBy(x => x.FamilyId).Select(g => new { g.Key, On = g.Max(x => x.On) })
            .ToDictionaryAsync(x => x.Key, x => x.On, ct);
    }
}
