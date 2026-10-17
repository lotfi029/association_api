using Beneficiaries.Contracts;
using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Beneficiaries;

/// <summary>BS-A4: Kitchen's rows pointing at a beneficiary - meal-distribution lines, every status. Org-wide by
/// design: a delete must see every kitchen.</summary>
internal sealed class KitchenBeneficiaryUsageProbe(KitchenDbContext db) : IBeneficiaryUsageProbe
{
#pragma warning disable AMS0002 // BS-A8 (M3): the cancelled share joins the line's header (a watched set) - org-wide by design, counts only.
    public async Task<IReadOnlyList<BeneficiaryUsage>> CountAsync(Guid beneficiaryId, CancellationToken ct = default) =>
    [
        new("المطبخ", "وجبات موزعة", await db.MealDistributionLines.CountAsync(l => l.BeneficiaryId == beneficiaryId, ct),
            await db.MealDistributionLines.CountAsync(
                l => l.BeneficiaryId == beneficiaryId
                    && db.MealDistributions.Any(d => d.Id == l.DistributionId && d.Status == DocumentStatus.Cancelled), ct)),
    ];
#pragma warning restore AMS0002
}
