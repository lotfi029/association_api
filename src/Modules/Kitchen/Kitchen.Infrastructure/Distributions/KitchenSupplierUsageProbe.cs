using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Kitchen.Infrastructure.Distributions;

/// <summary>MSP: a donor receiving meals on a live distribution (Draft, Approved or Dispatched) can't become a Vendor -
/// a vendor never receives meals. Org-wide by design: the supplier check must see every kitchen.</summary>
internal sealed class KitchenSupplierUsageProbe(KitchenDbContext db) : ISupplierUsageProbe
{
#pragma warning disable AMS0002 // MSP: org-wide numbers of live distributions naming one supplier - a supplier-type change must see every kitchen.
    public async Task<IReadOnlyList<string>> LiveDonorDocumentsAsync(Guid supplierId, CancellationToken ct = default) =>
        await db.MealDistributions.AsNoTracking()
            .Where(d => d.Status != MealDistributionStatus.Delivered && d.Status != MealDistributionStatus.Cancelled
                && db.MealDistributionLines.Any(l => l.DistributionId == d.Id && l.SupplierId == supplierId))
            .OrderBy(d => d.Number)
            .Select(d => d.Number)
            .ToListAsync(ct);
#pragma warning restore AMS0002
}
