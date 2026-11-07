using Inventory.Domain.Enums;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>
/// KS-A1 (S1): the rules around a warehouse's kitchen link. The kitchen must exist and be active
/// (<see cref="IKitchenDirectory"/>), and the link may change only while the warehouse holds no stock
/// and no open document - a warehouse's history must never silently move between "main" and
/// "kitchen store".
/// <para>
/// <b>AMS0002-exempt, per-method</b> (<see cref="IsLockedAsync"/>): an org-wide administrative check on
/// ONE named warehouse ("is anything still open here?"), called only from the Warehouses.Create/Update
/// handlers, which are deliberately never warehouse-scoped (N2) - narrowing it by the caller's scope
/// would let an administrator who keeps no warehouse re-link one that still holds stock. Listed in
/// Inventory's non-handler-helper list in CLAUDE.md.
/// </para>
/// </summary>
internal static class WarehouseKitchenLink
{
    public static async Task<bool> KitchenIsActiveAsync(IKitchenDirectory kitchens, Guid kitchenId, CancellationToken ct)
    {
        IReadOnlyList<KitchenRef> found = await kitchens.GetAsync([kitchenId], ct);
        return found.Count > 0 && found[0].IsActive;
    }

#pragma warning disable AMS0002 // org-wide admin check on one named warehouse - see class doc comment
    public static async Task<bool> IsLockedAsync(InventoryDbContext db, Guid warehouseId, CancellationToken ct) =>
        await db.Stock.AnyAsync(s => s.WarehouseId == warehouseId && s.Quantity > 0, ct)
        || await db.StockReceipts.AnyAsync(r => r.WarehouseId == warehouseId && r.Status == ReceiptStatus.Draft, ct)
        || await db.StockTransfers.AnyAsync(t => (t.SourceWarehouseId == warehouseId || t.DestinationWarehouseId == warehouseId)
            && (t.Status == TransferStatus.Draft || t.Status == TransferStatus.Dispatched), ct)
        || await db.StockAdjustments.AnyAsync(a => a.WarehouseId == warehouseId && a.Status == AdjustmentStatus.Draft, ct)
        || await db.StockReturns.AnyAsync(r => r.WarehouseId == warehouseId && r.Status == ReturnStatus.Draft, ct)
        || await db.Distributions.AnyAsync(d => d.WarehouseId == warehouseId && d.Status == DistributionStatus.Draft, ct)
        || await db.KitchenIssues.AnyAsync(i => i.WarehouseId == warehouseId && i.Status == KitchenIssueStatus.Draft, ct)
        || await db.KitchenReturnReceipts.AnyAsync(r => r.WarehouseId == warehouseId && r.Status == KitchenReturnReceiptStatus.Pending, ct)
        // INV2-S2a (review D-4): a Draft stock entry (or an InTransit transfer) on either side of this warehouse.
        || await db.StockEntries.AnyAsync(e => e.IsActive && (e.SourceWarehouseId == warehouseId || e.TargetWarehouseId == warehouseId)
            && (e.Status == StockEntryStatus.Draft || e.Status == StockEntryStatus.InTransit), ct)
        || await db.StockCounts.AnyAsync(c => c.IsActive && c.WarehouseId == warehouseId && c.Status == StockCountStatus.Draft, ct)
        // FIX-3 (C3): an open purchase order delivers into this warehouse - the kitchen link must not move under it.
        || await db.PurchaseOrders.AnyAsync(p => p.WarehouseId == warehouseId
            && (p.Status == PurchaseOrderStatus.Draft || p.Status == PurchaseOrderStatus.Sent || p.Status == PurchaseOrderStatus.PartiallyReceived), ct);
#pragma warning restore AMS0002
}
