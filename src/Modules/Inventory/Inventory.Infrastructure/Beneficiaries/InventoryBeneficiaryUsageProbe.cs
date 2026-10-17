using Beneficiaries.Contracts;
using Inventory.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Beneficiaries;

/// <summary>BS-A4: Inventory's rows pointing at a beneficiary - distributions and returns, every status (a cancelled
/// or draft document still names the beneficiary). Org-wide by design: a delete must see every warehouse.</summary>
internal sealed class InventoryBeneficiaryUsageProbe(InventoryDbContext db) : IBeneficiaryUsageProbe
{
#pragma warning disable AMS0002 // BS-A4: a beneficiary delete's usage count - org-wide by design, counts only (no row leaves).
    public async Task<IReadOnlyList<BeneficiaryUsage>> CountAsync(Guid beneficiaryId, CancellationToken ct = default) =>
    [
        new("المخزون", "توزيعات", await db.Distributions.CountAsync(d => d.BeneficiaryId == beneficiaryId, ct),
            await db.Distributions.CountAsync(d => d.BeneficiaryId == beneficiaryId && d.Status == DistributionStatus.Cancelled, ct)),
        new("المخزون", "مرتجعات", await db.StockReturns.CountAsync(r => r.BeneficiaryId == beneficiaryId, ct),
            await db.StockReturns.CountAsync(r => r.BeneficiaryId == beneficiaryId && r.Status == ReturnStatus.Cancelled, ct)),
    ];
#pragma warning restore AMS0002
}
