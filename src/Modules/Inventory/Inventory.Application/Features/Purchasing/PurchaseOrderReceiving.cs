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
    public static async Task<PurchaseOrder?> ApplyAsync(
        InventoryDbContext db, StockReceipt receipt, IEnumerable<StockReceiptItem> items, int sign, CancellationToken ct)
    {
        if (receipt.PurchaseOrderId is not { } purchaseOrderId)
        {
            return null;
        }

        PurchaseOrder? order = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == purchaseOrderId, ct);
        if (order is null)
        {
            return null;
        }

        List<PurchaseOrderLine> lines = await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == order.Id).ToListAsync(ct);
        foreach (IGrouping<Guid, StockReceiptItem> product in items.GroupBy(i => i.ProductId))
        {
            lines.FirstOrDefault(l => l.ProductId == product.Key)?.AddReceived(sign * product.Sum(i => i.Quantity));
        }

        order.RecomputeReceiptStatus(lines);
        order.MarkLinesChanged();
        return order;
    }
}
