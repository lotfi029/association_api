using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Kitchen.Infrastructure.Distributions;

/// <summary>MSP / PNK D13: a supplier named by a live meal distribution (Draft, Approved or Dispatched - the
/// <c>MealRecipient</c> rule) or as the sponsor of a live production line (not Produced, closed or cancelled - the
/// <c>LineSponsor</c> rule) keeps a type those rules allow. Org-wide by design: the supplier check must see every line.</summary>
internal sealed class KitchenSupplierUsageProbe(KitchenDbContext db) : ISupplierUsageProbe
{
#pragma warning disable AMS0002 // MSP / PNK D13: org-wide numbers of live documents naming one supplier - a supplier-type change must see them all.
    public async Task<IReadOnlyList<SupplierUsage>> LiveUsageAsync(Guid supplierId, CancellationToken ct = default)
    {
        List<string> distributions = await db.MealDistributions.AsNoTracking()
            .Where(d => d.Status != MealDistributionStatus.Delivered && d.Status != MealDistributionStatus.Cancelled
                && db.MealDistributionLines.Any(l => l.DistributionId == d.Id && l.SupplierId == supplierId))
            .OrderBy(d => d.Number)
            .Select(d => d.Number)
            .ToListAsync(ct);
        List<string> lines = await db.ProductionLines.AsNoTracking()
            .Where(l => l.SponsorSupplierId == supplierId && l.Status != ProductionLineStatus.Produced
                && l.Status != ProductionLineStatus.ClosedShort && l.Status != ProductionLineStatus.Cancelled)
            .OrderBy(l => l.Number)
            .Select(l => l.Number)
            .ToListAsync(ct);
        return
        [
            .. distributions.Select(n => new SupplierUsage(SupplierFeatures.MealRecipient, n)),
            .. lines.Select(n => new SupplierUsage(SupplierFeatures.LineSponsor, n)),
        ];
    }
#pragma warning restore AMS0002
}
