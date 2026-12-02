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
/// a donor's never is. The kitchen is the warehouse's <c>KitchenId</c> (a kitchen store) or the linked purchase order's
/// source kitchen; the season is the receipt's, else the purchase order's.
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
        Guid warehouseId, Guid? purchaseOrderId, Guid? receiptSeasonId, IReadOnlyList<(decimal Quantity, decimal? UnitValue)> items,
        DateTimeOffset now, CancellationToken ct)
    {
        if (!await IsVendorAsync(suppliers, supplierId, ct))
        {
            return;
        }

        var target = await db.Warehouses.Where(w => w.Id == warehouseId).Select(w => new { w.KitchenId, w.FundId }).FirstOrDefaultAsync(ct);
        Guid? kitchenId = target?.KitchenId;
        Guid? seasonId = receiptSeasonId;
        if (purchaseOrderId is Guid poId)
        {
            var po = await db.PurchaseOrders.AsNoTracking().Where(p => p.Id == poId).Select(p => new { p.SourceKitchenId, p.SeasonId }).FirstOrDefaultAsync(ct);
            kitchenId ??= po?.SourceKitchenId;
            seasonId ??= po?.SeasonId;
        }

        List<(decimal Quantity, decimal? UnitValue)> valued = [.. items.Where(i => i.UnitValue is not null)];
        decimal total = Math.Round(valued.Sum(i => i.Quantity * i.UnitValue!.Value), 2, MidpointRounding.AwayFromZero);

        db.Outbox().Enqueue(new VendorReceiptConfirmed(
            Guid.CreateVersion7(), now, receiptId, receiptNumber, receiptDate, supplierId, warehouseId,
            kitchenId, purchaseOrderId, kitchenId is null ? null : seasonId, total, valued.Count, items.Count - valued.Count, target?.FundId));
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

    private static async Task<bool> IsVendorAsync(ISupplierDirectory suppliers, Guid supplierId, CancellationToken ct) =>
        (await suppliers.GetAsync([supplierId], ct)).FirstOrDefault()?.SupplierType == "Vendor";
}
