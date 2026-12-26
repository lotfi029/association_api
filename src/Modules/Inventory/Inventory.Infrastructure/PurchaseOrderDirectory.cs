using Inventory.Contracts;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Domain.Purchasing;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>KS-A2 (P14): <see cref="IPurchaseOrderDirectory"/> - number and status by id, for the kitchen's
/// order DTOs. <b>AMS0002-exempt, per-method</b>: the ids come from material requests / lines the Kitchen caller has
/// already read through its own kitchen scope; only number/status leave this method.</summary>
internal sealed class PurchaseOrderDirectory(InventoryDbContext db, IKitchenWarehouseReader kitchenWarehouses) : IPurchaseOrderDirectory
{
#pragma warning disable AMS0002 // ids from kitchen-scoped material requests; number/status only - see class doc comment
    public async Task<IReadOnlyList<PurchaseOrderRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        var orders = await db.PurchaseOrders.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Number, p.Status, p.WarehouseId, p.SupplierId, p.SentAtUtc, p.CreatedAtUtc })
            .ToListAsync(ct);

        // FIX-4 (m10): a Received or ClosedShort PO was received when its latest confirmed linked receipt was confirmed
        // (the receipt ledger row's date) - not the PO's own UpdatedAtUtc, and not null for ClosedShort.
        Guid[] done = [.. orders
            .Where(p => p.Status is Domain.Enums.PurchaseOrderStatus.Received or Domain.Enums.PurchaseOrderStatus.ClosedShort)
            .Select(p => p.Id)];
        Dictionary<Guid, DateTime> receivedAt = done.Length == 0
            ? []
            : await db.StockDocuments.AsNoTracking()
                .Where(r => r.DocType == DocType.PurchaseReceipt && !r.IsReturn && r.PurchaseOrderId != null && done.Contains(r.PurchaseOrderId.Value)
                    && r.Status == DocStatus.Submitted && r.IsActive && r.SubmittedAtUtc != null)
                .GroupBy(r => r.PurchaseOrderId!.Value)
                .Select(g => new { g.Key, At = g.Max(r => r.SubmittedAtUtc!.Value) })
                .ToDictionaryAsync(x => x.Key, x => x.At, ct);

        return [.. orders.Select(p => new PurchaseOrderRef(
            p.Id, p.Number, p.Status.ToString(), p.WarehouseId, p.SupplierId, p.SentAtUtc,
            receivedAt.TryGetValue(p.Id, out DateTime at) ? at : null, p.CreatedAtUtc))];
    }

    public async Task<IReadOnlyList<PurchaseOrderItemTotal>> GetItemTotalsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await db.PurchaseOrderLines.AsNoTracking()
            .Where(l => ids.Contains(l.PurchaseOrderId))
            .Select(l => new { l.PurchaseOrderId, l.ProductId, Ordered = l.Quantity * l.ConversionFactor, Received = l.ReceivedQuantity * l.ConversionFactor })
            .ToListAsync(ct);
        return [.. rows.GroupBy(r => (r.PurchaseOrderId, r.ProductId))
            .Select(g => new PurchaseOrderItemTotal(g.Key.PurchaseOrderId, g.Key.ProductId, g.Sum(r => r.Ordered), g.Sum(r => r.Received)))];
    }

    /// <summary>KH: the open POs of production - into a warehouse of «مخازن المطبخ» (or the old kitchen store) or raised by a
    /// production line. The warehouse rule is the one behind the order's <c>ToKitchen</c>. Org-wide by design: number, status and dates only.</summary>
    public async Task<IReadOnlyList<PurchaseOrderRef>> ListOpenForKitchenAsync(CancellationToken ct = default)
    {
        IReadOnlyList<Guid> kitchenIds = await kitchenWarehouses.GetIdsAsync(ct);
        var orders = await db.PurchaseOrders.AsNoTracking()
            .Where(p => (kitchenIds.Contains(p.WarehouseId) || db.Warehouses.Any(w => w.Id == p.WarehouseId && w.IsKitchenStore)
                    || p.ExternalRefType != null && p.ExternalRefType.StartsWith("Kitchen"))
                && (p.Status == PurchaseOrderStatus.Draft || p.Status == PurchaseOrderStatus.InProgress
                    || p.Status == PurchaseOrderStatus.PartiallyReceived))
            .OrderBy(p => p.Number).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Number, p.Status, p.WarehouseId, p.SupplierId, p.SentAtUtc, p.CreatedAtUtc })
            .ToListAsync(ct);
        return [.. orders.Select(p => new PurchaseOrderRef(
            p.Id, p.Number, p.Status.ToString(), p.WarehouseId, p.SupplierId, p.SentAtUtc, null, p.CreatedAtUtc))];
    }

    /// <summary>Finance's «المصدر»: the rule of <see cref="ListOpenForKitchenAsync"/> for one receipt or return, in any status.
    /// The ids come from an Inventory event; only yes or no leaves this method.</summary>
    public async Task<bool> IsForKitchenAsync(Guid? purchaseOrderId, Guid warehouseId, CancellationToken ct = default)
    {
        IReadOnlyList<Guid> kitchenIds = await kitchenWarehouses.GetIdsAsync(ct);
        return kitchenIds.Contains(warehouseId)
            || await db.Warehouses.AsNoTracking().AnyAsync(w => w.Id == warehouseId && w.IsKitchenStore, ct)
            || purchaseOrderId is { } orderId && await db.PurchaseOrders.AsNoTracking().AnyAsync(
                p => p.Id == orderId
                    && (kitchenIds.Contains(p.WarehouseId) || db.Warehouses.Any(w => w.Id == p.WarehouseId && w.IsKitchenStore)
                        || p.ExternalRefType != null && p.ExternalRefType.StartsWith("Kitchen")), ct);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // one warehouse the Kitchen caller resolved from «مخازن المطبخ» (the kitchen has no warehouse scope); items and quantities only
    public async Task<IReadOnlyList<PurchaseOrderItemOnTheWay>> ListOnTheWayAsync(Guid warehouseId, CancellationToken ct = default)
    {
        var rows = await db.PurchaseOrders.AsNoTracking()
            .Where(p => p.WarehouseId == warehouseId
                && (p.Status == PurchaseOrderStatus.InProgress || p.Status == PurchaseOrderStatus.PartiallyReceived))
            .Join(db.PurchaseOrderLines, p => p.Id, l => l.PurchaseOrderId,
                (p, l) => new { l.ProductId, l.Quantity, l.ReceivedQuantity, l.ConversionFactor })
            .ToListAsync(ct);
        return [.. rows.GroupBy(r => r.ProductId)
            .Select(g => new PurchaseOrderItemOnTheWay(
                g.Key, g.Sum(r => PurchaseOrderLine.RemainingStockQty(r.Quantity, r.ReceivedQuantity, r.ConversionFactor))))
            .Where(i => i.Quantity > 0)];
    }
#pragma warning restore AMS0002
}
