using Inventory.Contracts;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>
/// KS-A2 (P5): <see cref="IKitchenStoreStockReader"/>. "Non-expired" = the batch has no expiry or expires on
/// or after <c>asOf</c> (Produce's definition). The kitchen's open material requests (Submitted /
/// PartiallyIssued, read through <see cref="IKitchenRequestReader"/>) reserve their unissued remainder
/// against the store, so stock already promised is not offered twice.
/// <para>
/// <b>AMS0002-exempt, per-method</b> (<see cref="GetAsync"/>): reads <c>Stock</c> across the kitchen's stores
/// and the main warehouses with no warehouse scope - an availability figure for the Kitchen module, whose
/// caller has already passed its own KITCHEN scope check (<c>KitchenScopeGuard</c>); a kitchen user holds no
/// warehouse scope, so narrowing by it would always answer "nothing". Only per-product totals leave this
/// method. Listed in Inventory's non-handler-helper list in CLAUDE.md.
/// </para>
/// </summary>
internal sealed class KitchenStoreStockReader(InventoryDbContext db, IKitchenRequestReader requests) : IKitchenStoreStockReader
{
    public async Task<IReadOnlyList<KitchenStoreRef>> GetStoresAsync(Guid kitchenId, CancellationToken ct = default) =>
        await db.Warehouses.AsNoTracking()
            .Where(w => w.KitchenId == kitchenId && w.IsActive)
            .OrderBy(w => w.Code).ThenBy(w => w.Id)
            .Select(w => new KitchenStoreRef(w.Id, w.Code, w.NameAr))
            .ToListAsync(ct);

#pragma warning disable AMS0002 // availability totals for the Kitchen module - see class doc comment
    public async Task<IReadOnlyList<KitchenStoreStockRef>> GetAsync(Guid kitchenId, IReadOnlyCollection<Guid> productIds, DateOnly asOf, CancellationToken ct = default)
    {
        Guid[] storeIds = await db.Warehouses.Where(w => w.KitchenId == kitchenId && w.IsActive).Select(w => w.Id).ToArrayAsync(ct);

        // INV3-KITCHEN-DEFERRED (plan §2): read straight from StockBalances (stock unit; no expiry in V3, D12).
        var rows = await db.StockBalances.AsNoTracking()
            .Where(s => productIds.Contains(s.ItemId) && s.ActualQty > 0)
            .Join(db.Warehouses, x => x.WarehouseId, w => w.Id, (x, w) => new { ProductId = x.ItemId, x.WarehouseId, Quantity = x.ActualQty, w.KitchenId, w.IsActive })
            .ToListAsync(ct);
        _ = asOf;

        var main = rows.Where(r => r.KitchenId == null && r.IsActive)
            .GroupBy(r => r.ProductId).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity));

        if (storeIds.Length == 0)
        {
            // Legacy mode: a kitchen with no store draws on the main inventory, as before KS.
            return [.. productIds.Select(p => new KitchenStoreStockRef(p, main.GetValueOrDefault(p), 0))];
        }

        var inStores = rows.Where(r => storeIds.Contains(r.WarehouseId))
            .GroupBy(r => r.ProductId).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity));

        MaterialRequestPage open = await requests.GetOpenPageAsync(kitchenId, 0, 1000, ct);
        var reserved = open.Items
            .SelectMany(r => r.Lines)
            .GroupBy(l => l.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(l => Math.Max(0, l.RequestedQty - l.IssuedQty)));

        return [.. productIds.Select(p => new KitchenStoreStockRef(
            p, Math.Max(0, inStores.GetValueOrDefault(p) - reserved.GetValueOrDefault(p)), main.GetValueOrDefault(p)))];
    }
#pragma warning restore AMS0002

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
                && (p.Status == PurchaseOrderStatus.Draft || p.Status == PurchaseOrderStatus.Sent || p.Status == PurchaseOrderStatus.PartiallyReceived))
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
/// order DTOs. <b>AMS0002-exempt, per-method</b>: the ids come from production orders the Kitchen caller has
/// already read through its own kitchen scope; only number/status leave this method.</summary>
internal sealed class PurchaseOrderDirectory(InventoryDbContext db) : IPurchaseOrderDirectory
{
#pragma warning disable AMS0002 // ids from kitchen-scoped production orders; number/status only - see class doc comment
    public async Task<IReadOnlyList<PurchaseOrderRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        var orders = await db.PurchaseOrders.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Number, p.Status, p.WarehouseId, p.SupplierId, p.SentAtUtc })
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
            receivedAt.TryGetValue(p.Id, out DateTime at) ? at : null))];
    }
#pragma warning restore AMS0002

    /// <summary>SE-A3: with the E4 estimate and the actual receipt unit value (<see cref="Costing.PurchaseOrderLines"/>).</summary>
    public Task<IReadOnlyList<PurchaseOrderLineRef>> GetLinesAsync(Guid purchaseOrderId, CancellationToken ct = default) =>
        Costing.PurchaseOrderLines.ForAsync(db, purchaseOrderId, ct);

    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<PurchaseOrderLineRef>>> GetLinesManyAsync(
        IReadOnlyCollection<Guid> purchaseOrderIds, CancellationToken ct = default) =>
        Costing.PurchaseOrderLines.ForManyAsync(db, purchaseOrderIds, ct);

#pragma warning disable AMS0002 // receipts of one purchase order the kitchen caller already holds - numbers only
    public async Task<IReadOnlyList<PurchaseOrderReceiptRef>> GetReceiptsAsync(Guid purchaseOrderId, CancellationToken ct = default) =>
        [.. (await db.StockDocuments.AsNoTracking()
            .Where(r => r.DocType == DocType.PurchaseReceipt && !r.IsReturn && r.PurchaseOrderId == purchaseOrderId && r.IsActive)
            .OrderBy(r => r.Number)
            .Select(r => new { r.Id, r.Number, r.Status, r.PostingDate })
            .ToListAsync(ct))
            .Select(r => new PurchaseOrderReceiptRef(r.Id, r.Number, ReceiptStatusText(r.Status), r.PostingDate))];

    /// <summary>P1: the receipt status words Kitchen already reads (Confirmed / Draft / Cancelled).</summary>
    private static string ReceiptStatusText(DocStatus status) => status switch
    {
        DocStatus.Submitted => "Confirmed",
        DocStatus.Cancelled => "Cancelled",
        _ => "Draft",
    };
#pragma warning restore AMS0002
}
