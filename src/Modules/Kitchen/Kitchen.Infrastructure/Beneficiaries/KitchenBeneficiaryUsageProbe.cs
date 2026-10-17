using Beneficiaries.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Beneficiaries;

/// <summary>BS-A4: Kitchen's rows pointing at a beneficiary - meal-distribution lines, every status. Org-wide by
/// design: a delete must see every kitchen.</summary>
internal sealed class KitchenBeneficiaryUsageProbe(KitchenDbContext db) : IBeneficiaryUsageProbe
{
    public async Task<IReadOnlyList<BeneficiaryUsage>> CountAsync(Guid beneficiaryId, CancellationToken ct = default) =>
    [
        new("المطبخ", "وجبات موزعة", await db.MealDistributionLines.CountAsync(l => l.BeneficiaryId == beneficiaryId, ct)),
    ];
}
