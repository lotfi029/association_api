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
/// </summary>
internal sealed class UnitCostEstimator(InventoryDbContext db, ISupplierCatalogue catalogue) : IUnitCostEstimator
{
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
        foreach (IGrouping<Guid, SupplierCatalogueEntry> product in rows.Where(r => r.LastKnownUnitValue is not null).GroupBy(r => r.ProductId))
        {
            SupplierCatalogueEntry best = product.OrderByDescending(r => r.IsPreferred).ThenByDescending(r => r.LastKnownUnitValue).First();
            result[product.Key] = new UnitCostEstimate(product.Key, best.LastKnownUnitValue, UnitCostSources.Catalogue);
        }

        Guid[] remaining = [.. ids.Where(p => !result.ContainsKey(p))];
        if (remaining.Length > 0)
        {
            var lastReceipts = await db.StockReceiptItems.AsNoTracking()
                .Where(i => remaining.Contains(i.ProductId) && i.UnitValue != null)
                .Join(db.StockReceipts.Where(r => r.Status == ReceiptStatus.Confirmed), i => i.ReceiptId, r => r.Id,
                    (i, r) => new { i.ProductId, i.UnitValue, r.ReceiptDate, r.CreatedAtUtc })
                .ToListAsync(ct);
            foreach (var product in lastReceipts.GroupBy(x => x.ProductId))
            {
                var last = product.OrderByDescending(x => x.ReceiptDate).ThenByDescending(x => x.CreatedAtUtc).First();
                result[product.Key] = new UnitCostEstimate(product.Key, last.UnitValue, UnitCostSources.LastReceipt);
            }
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
        var receipts = await db.StockReceipts.AsNoTracking()
            .Where(r => r.SeasonId == seasonId && r.Status == ReceiptStatus.Confirmed)
            .OrderBy(r => r.ReceiptDate).ThenBy(r => r.ReceiptNumber)
            .Select(r => new { r.Id, r.ReceiptNumber, r.SupplierId, r.ReceiptDate, r.PurchaseOrderId })
            .ToListAsync(ct);
        Guid[] ids = [.. receipts.Select(r => r.Id)];
        ILookup<Guid, SeasonReceiptLine> lines = (await db.StockReceiptItems.AsNoTracking()
                .Where(i => ids.Contains(i.ReceiptId))
                .Select(i => new { i.ReceiptId, i.ProductId, i.Quantity, i.UnitValue })
                .ToListAsync(ct))
            .ToLookup(i => i.ReceiptId, i => new SeasonReceiptLine(i.ProductId, i.Quantity, i.UnitValue));
        return [.. receipts.Select(r => new SeasonReceiptRef(r.Id, r.ReceiptNumber, r.SupplierId, r.ReceiptDate, r.PurchaseOrderId, [.. lines[r.Id]]))];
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
        List<SeasonPurchaseOrderRef> result = [];
        foreach (var order in orders)
        {
            result.Add(new SeasonPurchaseOrderRef(
                order.Id, order.Number, order.SupplierId, order.Status.ToString(), await PurchaseOrderLines.ForAsync(db, order.Id, ct)));
        }

        return result;
    }
#pragma warning restore AMS0002
}

/// <summary>SE-A3: a purchase order's lines with their estimate and the quantity-weighted unit value of the confirmed
/// receipts that delivered them. Lines and receipt items are not watched types; the receipts filter is by the PO id.</summary>
internal static class PurchaseOrderLines
{
#pragma warning disable AMS0002 // receipts of one purchase order the caller already holds - only unit values leave
    public static async Task<IReadOnlyList<PurchaseOrderLineRef>> ForAsync(InventoryDbContext db, Guid purchaseOrderId, CancellationToken ct)
    {
        var lines = await db.PurchaseOrderLines.AsNoTracking()
            .Where(l => l.PurchaseOrderId == purchaseOrderId)
            .Select(l => new { l.ProductId, l.Quantity, l.ReceivedQuantity, l.EstimatedUnitCost })
            .ToListAsync(ct);
        var received = await db.StockReceiptItems.AsNoTracking()
            .Where(i => i.UnitValue != null)
            .Join(db.StockReceipts.Where(r => r.PurchaseOrderId == purchaseOrderId && r.Status == ReceiptStatus.Confirmed),
                i => i.ReceiptId, r => r.Id, (i, r) => new { i.ProductId, i.Quantity, UnitValue = i.UnitValue!.Value })
            .ToListAsync(ct);
        var actual = received.GroupBy(r => r.ProductId)
            .Where(g => g.Sum(r => r.Quantity) > 0)
            .ToDictionary(g => g.Key, g => Math.Round(g.Sum(r => r.Quantity * r.UnitValue) / g.Sum(r => r.Quantity), 4));
        return [.. lines.Select(l => new PurchaseOrderLineRef(
            l.ProductId, l.Quantity, l.ReceivedQuantity, l.EstimatedUnitCost, actual.TryGetValue(l.ProductId, out decimal a) ? a : null))];
    }
#pragma warning restore AMS0002
}
