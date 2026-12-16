using Beneficiaries.Contracts;
using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Beneficiaries;

/// <summary>FAM-A4 (FAM-A0 R4/§6): meal-distribution lines of a Draft header on a family a merge would make inactive.
/// Org-wide by design: a merge must see every kitchen.</summary>
internal sealed class KitchenFamilyRestructureBlockerProbe(KitchenDbContext db) : IFamilyRestructureBlockerProbe
{
    public async Task<IReadOnlyList<FamilyRestructureBlocker>> CountAsync(Guid familyId, CancellationToken ct = default) =>
    [
        new("draftMealLine", "المطبخ", "وجبات في توزيع لم يُصرف بعد", await db.MealDistributionLines.CountAsync(
            l => l.FamilyId == familyId && db.MealDistributions.Any(d => d.Id == l.DistributionId && (d.Status == MealDistributionStatus.Draft || d.Status == MealDistributionStatus.Approved)), ct)),
    ];
}
