using BuildingBlocks.Outbox;
using Finance.Contracts.Events;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Documents;

/// <summary>
/// Finance F6 (O5): the two vendor-receipt events, published in the caller's own save - after the existing confirm or
/// cancel writes, changing none of them (the F6 before/after proof: the same confirm gives an identical response and
/// identical stock rows). Only a <b>Vendor</b> supplier's receipt is published (through <see cref="ISupplierDirectory"/>);
/// a donor's never is. Production without kitchens: no kitchen and no season; the fund is the purchase order's
/// <c>FundId</c>, else the receiving warehouse's.
/// <para><b>AMS0002-exempt, per-method</b> (<see cref="ConfirmedAsync"/>): both callers already passed
/// <c>WarehouseScopeGuard</c> on the receipt's warehouse, and the only watched read is the receipt's own linked purchase
/// order (which shares that warehouse) - the <c>PurchaseOrderReceiving.ApplyAsync</c> shape. Listed in CLAUDE.md.</para>
/// </summary>
internal static class VendorReceiptEvents
{
#pragma warning disable AMS0002 // the caller passed the receipt's warehouse guard; the only watched read is that receipt's own PO - see class doc comment
    /// <summary>INV2: a Purchase stock entry raises the event with the entry's id and number in <c>ReceiptId</c>/<c>ReceiptNumber</c>
    /// (P1: the payload is unchanged).</summary>
    public static async Task ConfirmedAsync(
        InventoryDbContext db, ISupplierDirectory suppliers, Guid receiptId, string receiptNumber, DateOnly receiptDate, Guid supplierId,
        Guid warehouseId, Guid? purchaseOrderId, IReadOnlyList<(decimal Quantity, decimal? UnitValue)> items,
        DateTimeOffset now, CancellationToken ct)
    {
        if (!await IsVendorAsync(suppliers, supplierId, ct))
        {
            return;
        }

        Guid? fundId = purchaseOrderId is Guid poId
            ? await db.PurchaseOrders.AsNoTracking().Where(p => p.Id == poId).Select(p => p.FundId).FirstOrDefaultAsync(ct)
            : null;
        fundId ??= await db.Warehouses.Where(w => w.Id == warehouseId).Select(w => w.FundId).FirstOrDefaultAsync(ct);

        List<(decimal Quantity, decimal? UnitValue)> valued = [.. items.Where(i => i.UnitValue is not null)];
        decimal total = Math.Round(valued.Sum(i => i.Quantity * i.UnitValue!.Value), 2, MidpointRounding.AwayFromZero);

        db.Outbox().Enqueue(new VendorReceiptConfirmed(
            Guid.CreateVersion7(), now, receiptId, receiptNumber, receiptDate, supplierId, warehouseId,
            null, purchaseOrderId, null, total, valued.Count, items.Count - valued.Count, fundId));
    }
#pragma warning restore AMS0002

    public static async Task CancelledAsync(
        InventoryDbContext db, ISupplierDirectory suppliers, Guid receiptId, string receiptNumber, Guid supplierId, string? reason, DateTimeOffset now, CancellationToken ct)
    {
        if (await IsVendorAsync(suppliers, supplierId, ct))
        {
            db.Outbox().Enqueue(new VendorReceiptCancelled(Guid.CreateVersion7(), now, receiptId, receiptNumber, reason));
        }
    }

#pragma warning disable AMS0002 // PO-6S G1: same shape as ConfirmedAsync - the caller passed the return's warehouse guard; the only watched read is its own PO
    /// <summary>PO-6S G1: a submitted vendor purchase return. Total = Σ the lines' posted amounts (a line with no amount is unvalued).</summary>
    public static async Task ReturnConfirmedAsync(
        InventoryDbContext db, ISupplierDirectory suppliers, Guid returnId, string returnNumber, DateOnly returnDate, Guid supplierId,
        Guid warehouseId, Guid? purchaseOrderId, Guid? originalReceiptId, IReadOnlyList<decimal?> amounts, DateTimeOffset now, CancellationToken ct)
    {
        if (!await IsVendorAsync(suppliers, supplierId, ct))
        {
            return;
        }

        // A return doesn't copy its receipt's PO: read it from the original receipt.
        purchaseOrderId ??= originalReceiptId is Guid original
            ? await db.StockDocuments.AsNoTracking().Where(d => d.Id == original).Select(d => d.PurchaseOrderId).FirstOrDefaultAsync(ct)
            : null;
        Guid? fundId = purchaseOrderId is Guid poId
            ? await db.PurchaseOrders.AsNoTracking().Where(p => p.Id == poId).Select(p => p.FundId).FirstOrDefaultAsync(ct)
            : null;
        fundId ??= await db.Warehouses.Where(w => w.Id == warehouseId).Select(w => w.FundId).FirstOrDefaultAsync(ct);

        int valued = amounts.Count(a => a is not null);
        decimal total = Math.Round(Math.Abs(amounts.Sum(a => a ?? 0)), 2, MidpointRounding.AwayFromZero);
        db.Outbox().Enqueue(new VendorReturnConfirmed(
            Guid.CreateVersion7(), now, returnId, returnNumber, returnDate, supplierId, warehouseId, purchaseOrderId, originalReceiptId,
            total, valued, amounts.Count - valued, fundId));
    }
#pragma warning restore AMS0002

    public static async Task ReturnCancelledAsync(
        InventoryDbContext db, ISupplierDirectory suppliers, Guid returnId, string returnNumber, Guid supplierId, string? reason, DateTimeOffset now, CancellationToken ct)
    {
        if (await IsVendorAsync(suppliers, supplierId, ct))
        {
            db.Outbox().Enqueue(new VendorReturnCancelled(Guid.CreateVersion7(), now, returnId, returnNumber, reason));
        }
    }

    private static async Task<bool> IsVendorAsync(ISupplierDirectory suppliers, Guid supplierId, CancellationToken ct) =>
        (await suppliers.GetAsync([supplierId], ct)).FirstOrDefault()?.Allows(SupplierFeatures.PurchaseOrderSupplier) == true;
}
