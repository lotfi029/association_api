using Inventory.Contracts;
using Inventory.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>SE-2: two set-based reads whatever the key count (balances, then Draft issue lines).</summary>
internal sealed class StockAvailabilityReader(InventoryDbContext db) : IStockAvailabilityReader
{
#pragma warning disable AMS0002 // SE-2: org-wide by design - Finance names only its programs' own (item, warehouse) pairs; quantities and rates only.
    public async Task<IReadOnlyList<StockAvailability>> GetAsync(IReadOnlyCollection<StockKey> keys, CancellationToken ct = default)
    {
        if (keys.Count == 0)
        {
            return [];
        }

        Guid[] items = [.. keys.Select(k => k.ItemId).Distinct()];
        Guid[] warehouses = [.. keys.Select(k => k.WarehouseId).Distinct()];

        var balances = await db.StockBalances.AsNoTracking()
            .Where(b => items.Contains(b.ItemId) && warehouses.Contains(b.WarehouseId))
            .Select(b => new { b.ItemId, b.WarehouseId, b.ActualQty, b.ValuationRate })
            .ToListAsync(ct);

        var drafts = await (
            from d in db.StockDocuments.AsNoTracking()
            join i in db.StockDocumentItems.AsNoTracking() on d.Id equals i.DocumentId
            where d.IsActive && d.DocType == DocType.StockIssue && d.Status == DocStatus.Draft && !d.IsReturn
                && d.SourceWarehouseId != null && warehouses.Contains(d.SourceWarehouseId.Value) && items.Contains(i.ItemId)
            group i by new { i.ItemId, WarehouseId = d.SourceWarehouseId!.Value } into g
            select new { g.Key.ItemId, g.Key.WarehouseId, Qty = g.Sum(x => x.StockQty) }).ToListAsync(ct);

        return [.. keys.Distinct().Select(k =>
        {
            var b = balances.FirstOrDefault(x => x.ItemId == k.ItemId && x.WarehouseId == k.WarehouseId);
            decimal draft = drafts.Where(x => x.ItemId == k.ItemId && x.WarehouseId == k.WarehouseId).Sum(x => x.Qty);
            return new StockAvailability(k.ItemId, k.WarehouseId, b?.ActualQty ?? 0m, draft, b?.ValuationRate ?? 0m);
        })];
    }
#pragma warning restore AMS0002
}
