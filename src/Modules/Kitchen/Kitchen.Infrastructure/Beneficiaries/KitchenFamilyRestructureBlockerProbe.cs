using Beneficiaries.Contracts;
using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Beneficiaries;

/// <summary>FAM-A4 (FAM-A0 R4/§6): meal-distribution lines of a Draft header on a family a merge would make inactive.
/// Org-wide by design: a merge must see every kitchen.</summary>
internal sealed class KitchenFamilyRestructureBlockerProbe(KitchenDbContext db) : IFamilyRestructureBlockerProbe
{
#pragma warning disable AMS0002 // FAM-A4: a family merge's blocker count joins the line's header (a watched set) - org-wide by design, counts only.
    public async Task<IReadOnlyList<FamilyRestructureBlocker>> CountAsync(Guid familyId, CancellationToken ct = default) =>
    [
        new("draftMealLine", "المطبخ", "وجبات في توزيع لم يُصرف بعد", await db.MealDistributionLines.CountAsync(
            l => l.FamilyId == familyId && db.MealDistributions.Any(d => d.Id == l.DistributionId && (d.Status == MealDistributionStatus.Draft || d.Status == MealDistributionStatus.Approved)), ct)),
    ];
#pragma warning restore AMS0002
}
