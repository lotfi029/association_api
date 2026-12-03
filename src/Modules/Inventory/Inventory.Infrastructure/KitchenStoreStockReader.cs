using Inventory.Contracts;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>
/// KV2-K11: <see cref="IKitchenStoreStockReader"/> - the Inventory side of a kitchen season close check. Availability moved to
/// <c>IKitchenStockPosting</c> (KV2-K3), so this reader keeps only <see cref="GetCloseStateAsync"/>.
/// <para>
/// <b>AMS0002-exempt, per-method</b>: reads the kitchen's stores with no warehouse scope - the Kitchen caller has already passed
/// its own KITCHEN scope check; a kitchen user holds no warehouse scope. Listed in Inventory's non-handler-helper list in CLAUDE.md.
/// </para>
/// </summary>
internal sealed class KitchenStoreStockReader(InventoryDbContext db) : IKitchenStoreStockReader
{
#pragma warning disable AMS0002 // season close check for a caller that passed the kitchen scope - see GetCloseStateAsync's doc comment
    /// <summary>SE-A1 (N7): what keeps the kitchen's season open on the Inventory side - stock left in any
    /// of its stores (active or not), and open purchase orders into those stores or raised by the kitchen
    /// (a legacy-mode PO goes into a main warehouse). Same exemption as <see cref="GetAsync"/>: the Kitchen
    /// caller has passed its own kitchen scope, and holds no warehouse scope.</summary>
    public async Task<KitchenStoreCloseState> GetCloseStateAsync(Guid kitchenId, CancellationToken ct = default)
    {
        Guid[] storeIds = await db.Warehouses.Where(w => w.KitchenId == kitchenId).Select(w => w.Id).ToArrayAsync(ct);

        var stock = await db.StockBalances.AsNoTracking()
            .Where(s => storeIds.Contains(s.WarehouseId) && s.ActualQty > 0)
            .Join(db.Warehouses, s => s.WarehouseId, w => w.Id, (s, w) => new { s.WarehouseId, w.Code, ProductId = s.ItemId, Quantity = s.ActualQty })
            .Join(db.Items, x => x.ProductId, p => p.Id, (x, p) => new { x.WarehouseId, x.Code, x.ProductId, p.NameAr, x.Quantity })
            .ToListAsync(ct);

        List<KitchenStoreOpenPurchaseOrder> openPurchaseOrders = await db.PurchaseOrders.AsNoTracking()
            .Where(p => (storeIds.Contains(p.WarehouseId) || p.SourceKitchenId == kitchenId)
                && (p.Status == PurchaseOrderStatus.Draft || p.Status == PurchaseOrderStatus.KitchenApproved || p.Status == PurchaseOrderStatus.Sent || p.Status == PurchaseOrderStatus.PartiallyReceived))
            .OrderBy(p => p.Number)
            .Select(p => new KitchenStoreOpenPurchaseOrder(p.Id, p.Number, p.Status.ToString(), p.WarehouseId))
            .ToListAsync(ct);

        // KV2-K10 (SE-4): every Draft or InTransit V3 document into or out of the kitchen's stores (a transfer still to be
        // received, a draft return to the main warehouse) - the kitchen receives or cancels it before the season closes.
        List<KitchenStorePendingReturn> pendingReturns = await db.StockDocuments.AsNoTracking()
            .Where(d => d.IsActive && (d.Status == DocStatus.Draft || d.Status == DocStatus.InTransit)
                && (d.SourceWarehouseId != null && storeIds.Contains(d.SourceWarehouseId.Value)
                    || d.TargetWarehouseId != null && storeIds.Contains(d.TargetWarehouseId.Value)))
            .OrderBy(d => d.Number).ThenBy(d => d.Id)
            .Select(d => new KitchenStorePendingReturn(d.Id, d.Number, (d.TargetWarehouseId ?? d.SourceWarehouseId)!.Value))
            .ToListAsync(ct);

        return new KitchenStoreCloseState(
            [.. stock.GroupBy(s => new { s.WarehouseId, s.Code, s.ProductId, s.NameAr })
                .OrderBy(g => g.Key.Code, StringComparer.Ordinal).ThenBy(g => g.Key.NameAr, StringComparer.Ordinal)
                .Select(g => new KitchenStoreStockLine(g.Key.WarehouseId, g.Key.Code, g.Key.ProductId, g.Key.NameAr, g.Sum(x => x.Quantity)))],
            openPurchaseOrders,
            pendingReturns);
    }
#pragma warning restore AMS0002
}

/// <summary>KS-A2 (P14): <see cref="IPurchaseOrderDirectory"/> - number and status by id, for the kitchen's
/// order DTOs. <b>AMS0002-exempt, per-method</b>: the ids come from material requests / lines the Kitchen caller has
/// already read through its own kitchen scope; only number/status leave this method.</summary>
internal sealed class PurchaseOrderDirectory(InventoryDbContext db) : IPurchaseOrderDirectory
{
#pragma warning disable AMS0002 // ids from kitchen-scoped material requests; number/status only - see class doc comment
    public async Task<IReadOnlyList<PurchaseOrderRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        var orders = await db.PurchaseOrders.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Number, p.Status, p.WarehouseId, p.SupplierId, p.SentAtUtc, p.KitchenApprovedAtUtc, p.CreatedAtUtc })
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
            receivedAt.TryGetValue(p.Id, out DateTime at) ? at : null, p.KitchenApprovedAtUtc, p.CreatedAtUtc))];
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

    /// <summary>KH: the open POs of the kitchens' stores, or raised by the kitchens - one query. Org-wide by design: the Kitchen
    /// caller passed its kitchen scope; number, status and dates only.</summary>
    public async Task<IReadOnlyList<KitchenOpenPurchaseOrder>> ListOpenForKitchensAsync(IReadOnlyCollection<Guid>? kitchenIds, CancellationToken ct = default)
    {
        var stores = await db.Warehouses.AsNoTracking()
            .Where(w => w.KitchenId != null && (kitchenIds == null || kitchenIds.Contains(w.KitchenId.Value)))
            .Select(w => new { w.Id, KitchenId = w.KitchenId!.Value })
            .ToListAsync(ct);
        Guid[] storeIds = [.. stores.Select(s => s.Id)];
        var kitchenOfStore = stores.ToDictionary(s => s.Id, s => s.KitchenId);

        var orders = await db.PurchaseOrders.AsNoTracking()
            .Where(p => (storeIds.Contains(p.WarehouseId)
                    || p.SourceKitchenId != null && (kitchenIds == null || kitchenIds.Contains(p.SourceKitchenId.Value)))
                && (p.Status == PurchaseOrderStatus.Draft || p.Status == PurchaseOrderStatus.KitchenApproved
                    || p.Status == PurchaseOrderStatus.Sent || p.Status == PurchaseOrderStatus.PartiallyReceived))
            .OrderBy(p => p.Number).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Number, p.Status, p.WarehouseId, p.SupplierId, p.SentAtUtc, p.KitchenApprovedAtUtc, p.CreatedAtUtc, p.SourceKitchenId })
            .ToListAsync(ct);
        return [.. orders.Select(p => new KitchenOpenPurchaseOrder(
            kitchenOfStore.TryGetValue(p.WarehouseId, out Guid k) ? k : p.SourceKitchenId!.Value,
            new PurchaseOrderRef(p.Id, p.Number, p.Status.ToString(), p.WarehouseId, p.SupplierId, p.SentAtUtc, null, p.KitchenApprovedAtUtc, p.CreatedAtUtc)))];
    }
#pragma warning restore AMS0002
}
