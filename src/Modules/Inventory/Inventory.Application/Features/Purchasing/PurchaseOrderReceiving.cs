using BuildingBlocks.Outbox;
using Inventory.Contracts.Events;
using Inventory.Domain.Enums;
using Inventory.Domain.Purchasing;
using Inventory.Domain.Receiving;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Application.Features.Purchasing;

/// <summary>
/// KS-A2 (P9): a linked receipt's lines count towards its purchase order - each receipt line adds to the
/// PO line with the same product (over-receipt allowed and recorded; a product the PO never listed is
/// ignored), then the PO status follows (<see cref="PurchaseOrder.RecomputeReceiptStatus"/>).
/// <paramref name="sign"/> is +1 on confirm and -1 when a confirmed receipt is cancelled (FR-RCV-006
/// already allows that, so the counts are reversed rather than left inflated). Returns the PO, or null
/// when the receipt has none.
/// </summary>
internal static class PurchaseOrderReceiving
{
#pragma warning disable AMS0002 // callers passed the receipt warehouse guard; the PO shares that warehouse - see class doc comment
    public static Task<PurchaseOrder?> ApplyAsync(
        InventoryDbContext db, StockReceipt receipt, IEnumerable<StockReceiptItem> items, int sign, CancellationToken ct) =>
        ApplyAsync(db, receipt.PurchaseOrderId, items.Select(i => (i.ProductId, i.Quantity)), sign, ct);

    /// <summary>INV2: the value-based core (a stock entry receipt and the old receipt both call it).</summary>
    public static async Task<PurchaseOrder?> ApplyAsync(
        InventoryDbContext db, Guid? purchaseOrderId, IEnumerable<(Guid ProductId, decimal Quantity)> lines, int sign, CancellationToken ct)
    {
        if (purchaseOrderId is null)
        {
            return null;
        }

        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == purchaseOrderId.Value, ct);
        if (order is null)
        {
            return null;
        }

        List<PurchaseOrderLine> orderLines = await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == order.Id).ToListAsync(ct);
        foreach (IGrouping<Guid, (Guid ProductId, decimal Quantity)> product in lines.GroupBy(i => i.ProductId))
        {
            orderLines.FirstOrDefault(l => l.ProductId == product.Key)?.AddReceived(sign * product.Sum(i => i.Quantity));
        }

        order.RecomputeReceiptStatus(orderLines);
        order.MarkLinesChanged();
        return order;
    }
#pragma warning restore AMS0002

    /// <summary>The kitchen a PO serves: its warehouse's kitchen (a kitchen store), else the kitchen that raised it.</summary>
    public static async Task<Guid?> KitchenIdAsync(InventoryDbContext db, PurchaseOrder order, CancellationToken ct) =>
        await db.Warehouses.Where(w => w.Id == order.WarehouseId).Select(w => w.KitchenId).FirstOrDefaultAsync(ct) ?? order.SourceKitchenId;

    /// <summary>KS-A2 (P9) / FIX-1 (A1, C4): publish the PO's progress. <paramref name="fullyReceived"/> is the status
    /// after this change (Received, or ClosedShort - the kitchen tops up from what arrived); false on a cancelled
    /// receipt (the kitchen only refreshes readiness).</summary>
    public static async Task PublishReceivedAsync(InventoryDbContext db, PurchaseOrder order, DateTimeOffset now, CancellationToken ct)
    {
        Guid? kitchenId = await KitchenIdAsync(db, order, ct);
        bool closedShort = order.Status == PurchaseOrderStatus.ClosedShort;
        db.Outbox().Enqueue(new PurchaseOrderReceived(
            Guid.CreateVersion7(), now, order.Id, order.WarehouseId, kitchenId, order.SourceProductionOrderId,
            order.Status == PurchaseOrderStatus.Received || closedShort, closedShort ? true : null));
    }
}
