using Inventory.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Inventory.Infrastructure.Purchasing;

/// <summary>PNK D13: a supplier on an open purchase order (Draft, InProgress or PartiallyReceived) keeps a type
/// the <c>PurchaseOrderSupplier</c> rule allows. Org-wide by design: a supplier-type change must see every warehouse.</summary>
internal sealed class PurchaseOrderSupplierUsageProbe(InventoryDbContext db) : ISupplierUsageProbe
{
#pragma warning disable AMS0002 // PNK D13: org-wide numbers of open POs naming one supplier - master-data rule, numbers only.
    public async Task<IReadOnlyList<SupplierUsage>> LiveUsageAsync(Guid supplierId, CancellationToken ct = default) =>
        (await db.PurchaseOrders.AsNoTracking()
            .Where(p => p.SupplierId == supplierId
                && (p.Status == PurchaseOrderStatus.Draft || p.Status == PurchaseOrderStatus.InProgress
                    || p.Status == PurchaseOrderStatus.PartiallyReceived))
            .OrderBy(p => p.Number)
            .Select(p => p.Number)
            .ToListAsync(ct))
        .Select(n => new SupplierUsage(SupplierFeatures.PurchaseOrderSupplier, n)).ToList();
#pragma warning restore AMS0002
}
