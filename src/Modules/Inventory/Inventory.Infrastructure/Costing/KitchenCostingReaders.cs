using Inventory.Contracts;
using Inventory.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Inventory.Infrastructure.Costing;

/// <summary>
/// SE-A3 (E4): <see cref="IUnitCostEstimator"/>. Catalogue first - the preferred supplier's
/// <c>LastKnownUnitValue</c>, else the highest value any other supplier lists (a deterministic, conservative
/// choice: the plan names no tie-break) - then the product's last confirmed receipt unit value (latest receipt
/// date, then latest created), then none. <b>AMS0002-exempt, per-method</b>: a price reference across every
/// warehouse by product only - no document leaves this method, only one number per product (the
/// <c>KitchenStoreStockReader</c> shape).
/// <para>
/// <b>FIX-2 (B8):</b> only <b>active</b> suppliers count (catalogue rows and receipts alike, through
/// <see cref="ISupplierDirectory"/>), only a unit value <b>&gt; 0</b>, and the receipt step no longer loads every receipt
/// ever: SQL <c>DISTINCT ON (product, supplier)</c> returns the latest valued confirmed receipt line per pair, and the
/// latest pair with an active supplier wins per product (in memory, over at most products × suppliers rows).
/// </para>
/// </summary>
internal sealed class UnitCostEstimator(InventoryDbContext db, ISupplierCatalogue catalogue, ISupplierDirectory suppliers) : IUnitCostEstimator
{
    private sealed class LatestReceiptRow
    {
        public Guid ProductId { get; set; }
        public Guid SupplierId { get; set; }
        public decimal UnitValue { get; set; }
        public DateOnly ReceiptDate { get; set; }
        public DateTime CreatedAtUtc { get; set; }
    }

#pragma warning disable AMS0002 // a per-product price reference across warehouses - see class doc comment
    public async Task<IReadOnlyDictionary<Guid, UnitCostEstimate>> EstimateAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. productIds.Distinct()];
        Dictionary<Guid, UnitCostEstimate> result = [];
        if (ids.Length == 0)
        {
            return result;
        }

        (IReadOnlyList<SupplierCatalogueEntry> rows, _) = await catalogue.GetPageAsync(null, null, ids, 0, 5000, ct);
        rows = [.. rows.Where(r => r.LastKnownUnitValue is > 0)];

        // Receipts: the latest valued confirmed line per (product, supplier) - SQL DISTINCT ON, never every receipt.
        // INV2-S4: a receipt is a Submitted Donation/Purchase stock entry (IN-).
        int submitted = (int)StockEntryStatus.Submitted;
        int[] receiptPurposes = [(int)StockEntryPurpose.Donation, (int)StockEntryPurpose.Purchase];
        List<LatestReceiptRow> receiptRows = await db.Database.SqlQuery<LatestReceiptRow>($"""
            SELECT DISTINCT ON (i."ProductId", r."SupplierId")
                   i."ProductId", r."SupplierId", i."UnitValue", r."PostingDate" AS "ReceiptDate", r."CreatedAtUtc"
            FROM inv."StockEntryItems" i
            JOIN inv."StockEntries" r ON r."Id" = i."EntryId"
            WHERE r."Status" = {submitted} AND r."IsActive" AND r."Purpose" = ANY({receiptPurposes}) AND r."SupplierId" IS NOT NULL
              AND i."UnitValue" > 0 AND i."ProductId" = ANY({ids})
            ORDER BY i."ProductId", r."SupplierId", r."PostingDate" DESC, r."CreatedAtUtc" DESC
            """).ToListAsync(ct);

        Guid[] supplierIds = [.. rows.Select(r => r.SupplierId).Union(receiptRows.Select(r => r.SupplierId)).Distinct()];
        HashSet<Guid> active = supplierIds.Length == 0 ? [] : [.. (await suppliers.GetAsync(supplierIds, ct)).Where(s => s.IsActive).Select(s => s.Id)];

        foreach (IGrouping<Guid, SupplierCatalogueEntry> product in rows.Where(r => active.Contains(r.SupplierId)).GroupBy(r => r.ProductId))
        {
            SupplierCatalogueEntry best = product.OrderByDescending(r => r.IsPreferred).ThenByDescending(r => r.LastKnownUnitValue).First();
            result[product.Key] = new UnitCostEstimate(product.Key, best.LastKnownUnitValue, UnitCostSources.Catalogue);
        }

        Guid[] remaining = [.. ids.Where(p => !result.ContainsKey(p))];
        foreach (IGrouping<Guid, LatestReceiptRow> product in receiptRows
            .Where(r => remaining.Contains(r.ProductId) && active.Contains(r.SupplierId))
            .GroupBy(r => r.ProductId))
        {
            LatestReceiptRow last = product.OrderByDescending(x => x.ReceiptDate).ThenByDescending(x => x.CreatedAtUtc).First();
            result[product.Key] = new UnitCostEstimate(product.Key, last.UnitValue, UnitCostSources.LastReceipt);
        }

        foreach (Guid p in ids.Where(p => !result.ContainsKey(p)))
        {
            result[p] = new UnitCostEstimate(p, null, UnitCostSources.None);
        }

        return result;
    }
#pragma warning restore AMS0002
}

/// <summary>SE-A3: <see cref="IBatchDirectory"/> - batches are not an AMS0002-watched type.</summary>
internal sealed class BatchDirectory(InventoryDbContext db) : IBatchDirectory
{
    public async Task<IReadOnlyList<BatchRef>> GetAsync(IReadOnlyCollection<Guid> batchIds, CancellationToken ct = default) =>
        batchIds.Count == 0
            ? []
            : await db.ProductBatches.AsNoTracking()
                .Where(b => batchIds.Contains(b.Id))
                .Select(b => new BatchRef(b.Id, b.ProductId, b.BatchNumber, b.SupplierId, b.ExpiryDate, b.UnitValue))
                .ToListAsync(ct);
}

/// <summary>SE-A3 (R2): <see cref="ISeasonInventoryReader"/>. <b>AMS0002-exempt, per-method</b>: by season id, for a
/// Kitchen caller that has already passed its kitchen scope on that season; kitchen staff hold no warehouse scope.</summary>
internal sealed class SeasonInventoryReader(InventoryDbContext db) : ISeasonInventoryReader
{
#pragma warning disable AMS0002 // season inputs for a kitchen-scoped caller - see class doc comment
    public async Task<IReadOnlyList<SeasonReceiptRef>> GetReceiptsAsync(Guid seasonId, CancellationToken ct = default)
    {
        var receipts = await db.StockEntries.AsNoTracking()
            .Where(r => r.SeasonId == seasonId && r.Status == StockEntryStatus.Submitted && r.IsActive
                && (r.Purpose == StockEntryPurpose.Donation || r.Purpose == StockEntryPurpose.Purchase))
            .OrderBy(r => r.PostingDate).ThenBy(r => r.Number)
            .Select(r => new { r.Id, r.Number, SupplierId = r.SupplierId!.Value, r.PostingDate, r.PurchaseOrderId })
            .ToListAsync(ct);
        Guid[] ids = [.. receipts.Select(r => r.Id)];
        ILookup<Guid, SeasonReceiptLine> lines = (await db.StockEntryItems.AsNoTracking()
                .Where(i => ids.Contains(i.EntryId))
                .Select(i => new { i.EntryId, i.ProductId, i.Quantity, i.UnitValue })
                .ToListAsync(ct))
            .ToLookup(i => i.EntryId, i => new SeasonReceiptLine(i.ProductId, i.Quantity, i.UnitValue));
        return [.. receipts.Select(r => new SeasonReceiptRef(r.Id, r.Number, r.SupplierId, r.PostingDate, r.PurchaseOrderId, [.. lines[r.Id]]))];
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // season inputs for a kitchen-scoped caller - see class doc comment
    public async Task<IReadOnlyList<SeasonPurchaseOrderRef>> GetPurchaseOrdersAsync(Guid seasonId, CancellationToken ct = default)
    {
        var orders = await db.PurchaseOrders.AsNoTracking()
            .Where(p => p.SeasonId == seasonId && p.Status != PurchaseOrderStatus.Cancelled)
            .OrderBy(p => p.Number)
            .Select(p => new { p.Id, p.Number, p.SupplierId, p.Status })
            .ToListAsync(ct);
        // FIX-3 (C10): every PO's lines in two queries, not two per PO.
        IReadOnlyDictionary<Guid, IReadOnlyList<PurchaseOrderLineRef>> lines = await PurchaseOrderLines.ForManyAsync(db, [.. orders.Select(o => o.Id)], ct);
        return [.. orders.Select(o => new SeasonPurchaseOrderRef(o.Id, o.Number, o.SupplierId, o.Status.ToString(), lines.GetValueOrDefault(o.Id) ?? []))];
    }
#pragma warning restore AMS0002
}

/// <summary>SE-A3: a purchase order's lines with their estimate and the quantity-weighted unit value of the confirmed
/// receipts that delivered them. Lines and receipt items are not watched types; the receipts filter is by the PO id.</summary>
internal static class PurchaseOrderLines
{
    public static async Task<IReadOnlyList<PurchaseOrderLineRef>> ForAsync(InventoryDbContext db, Guid purchaseOrderId, CancellationToken ct) =>
        (await ForManyAsync(db, [purchaseOrderId], ct)).GetValueOrDefault(purchaseOrderId) ?? [];

    /// <summary>FIX-3 (C10): the lines of several purchase orders in two queries (lines, then valued confirmed receipt
    /// items), keyed by PO id.</summary>
#pragma warning disable AMS0002 // receipts of purchase orders the caller already holds - only unit values leave
    public static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<PurchaseOrderLineRef>>> ForManyAsync(
        InventoryDbContext db, IReadOnlyCollection<Guid> purchaseOrderIds, CancellationToken ct)
    {
        if (purchaseOrderIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<PurchaseOrderLineRef>>();
        }

        var lines = await db.PurchaseOrderLines.AsNoTracking()
            .Where(l => purchaseOrderIds.Contains(l.PurchaseOrderId))
            .Select(l => new { l.PurchaseOrderId, l.ProductId, l.Quantity, l.ReceivedQuantity, l.EstimatedUnitCost })
            .ToListAsync(ct);
        var received = await db.StockEntryItems.AsNoTracking()
            .Where(i => i.UnitValue != null)
            .Join(db.StockEntries.Where(r => r.PurchaseOrderId != null && purchaseOrderIds.Contains(r.PurchaseOrderId.Value)
                    && r.Status == StockEntryStatus.Submitted && r.IsActive),
                i => i.EntryId, r => r.Id, (i, r) => new { PurchaseOrderId = r.PurchaseOrderId!.Value, i.ProductId, i.Quantity, UnitValue = i.UnitValue!.Value })
            .ToListAsync(ct);
        var byKey = received.GroupBy(r => (r.PurchaseOrderId, r.ProductId)).ToDictionary(g => g.Key, g => g.ToList());

        return lines.GroupBy(l => l.PurchaseOrderId).ToDictionary(g => g.Key, g => (IReadOnlyList<PurchaseOrderLineRef>)[.. g.Select(l =>
        {
            List<(decimal Quantity, decimal UnitValue)> items = byKey.TryGetValue((l.PurchaseOrderId, l.ProductId), out var r)
                ? [.. r.Select(x => (x.Quantity, x.UnitValue))]
                : [];
            decimal valuedQty = items.Sum(x => x.Quantity);
            decimal? actual = valuedQty > 0 ? Math.Round(items.Sum(x => x.Quantity * x.UnitValue) / valuedQty, 4) : null;
            // FIX-2 (B1): the quantity the actual unit value covers - confirmed receipts WITH a unit value only.
            return new PurchaseOrderLineRef(l.ProductId, l.Quantity, l.ReceivedQuantity, l.EstimatedUnitCost, actual, valuedQty);
        })]);
    }
#pragma warning restore AMS0002
}
