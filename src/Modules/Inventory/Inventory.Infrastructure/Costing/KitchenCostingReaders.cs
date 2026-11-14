using Inventory.Contracts;
using Inventory.Domain.Documents;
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

        // Receipts: the latest valued submitted PR line per (item, supplier) - SQL DISTINCT ON, never every receipt.
        // INV3: the line's valuation rate is per stock unit (the kitchen's unit).
        int submitted = (int)DocStatus.Submitted, receipt = (int)DocType.PurchaseReceipt;
        List<LatestReceiptRow> receiptRows = await db.Database.SqlQuery<LatestReceiptRow>($"""
            SELECT DISTINCT ON (i."ItemId", r."SupplierId")
                   i."ItemId" AS "ProductId", r."SupplierId", i."ValuationRate" AS "UnitValue", r."PostingDate" AS "ReceiptDate", r."CreatedAtUtc"
            FROM inv."StockDocumentItems" i
            JOIN inv."StockDocuments" r ON r."Id" = i."DocumentId"
            WHERE r."Status" = {submitted} AND r."IsActive" AND r."DocType" = {receipt} AND NOT r."IsReturn" AND r."SupplierId" IS NOT NULL
              AND i."ValuationRate" > 0 AND i."ItemId" = ANY({ids})
            ORDER BY i."ItemId", r."SupplierId", r."PostingDate" DESC, r."CreatedAtUtc" DESC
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
