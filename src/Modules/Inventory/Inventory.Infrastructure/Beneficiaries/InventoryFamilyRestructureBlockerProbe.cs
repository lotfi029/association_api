using Beneficiaries.Contracts;
using Inventory.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Beneficiaries;

/// <summary>FAM-A4 (FAM-A0 R4/§6): draft distributions and returns on a family a merge would make inactive - they could
/// never be confirmed afterwards. Org-wide by design: a merge must see every warehouse.</summary>
internal sealed class InventoryFamilyRestructureBlockerProbe(InventoryDbContext db) : IFamilyRestructureBlockerProbe
{
#pragma warning disable AMS0002 // FAM-A4: a family merge's blocker count - org-wide by design, counts only (no row leaves).
    public async Task<IReadOnlyList<FamilyRestructureBlocker>> CountAsync(Guid familyId, CancellationToken ct = default) =>
    [
        new("draftDistribution", "المخزون", "توزيعات مسودة",
            await db.Distributions.CountAsync(d => d.BeneficiaryId == familyId && d.Status == DistributionStatus.Draft, ct)),
        new("draftReturn", "المخزون", "مرتجعات مسودة",
            await db.StockReturns.CountAsync(r => r.BeneficiaryId == familyId && r.Status == ReturnStatus.Draft, ct)),
    ];
#pragma warning restore AMS0002
}
