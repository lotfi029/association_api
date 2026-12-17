using Beneficiaries.Contracts;
using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Beneficiaries;

/// <summary>BS-A4: Kitchen's rows pointing at a beneficiary - meal-distribution lines, every status. Org-wide by
/// design: a delete must see every kitchen.</summary>
internal sealed class KitchenFamilyUsageProbe(KitchenDbContext db) : IFamilyUsageProbe
{
    public async Task<IReadOnlyList<FamilyUsage>> CountAsync(Guid beneficiaryId, CancellationToken ct = default) =>
    [
        new("المطبخ", "وجبات موزعة", await db.MealDistributionLines.CountAsync(l => l.FamilyId == beneficiaryId, ct),
            await db.MealDistributionLines.CountAsync(
                l => l.FamilyId == beneficiaryId
                    && db.MealDistributions.Any(d => d.Id == l.DistributionId && d.Status == MealDistributionStatus.Cancelled), ct)),
    ];
}
