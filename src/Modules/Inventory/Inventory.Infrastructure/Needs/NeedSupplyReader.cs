using Inventory.Contracts.Needs;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Domain.Lending;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Needs;

/// <summary>NWF N2 (04 "Contracts"): free stock for needs, batched - a fixed number of queries whatever the count. D7: every
/// warehouse that can issue to a family counts (active, not a kitchen store), whatever the caller's own warehouses.</summary>
internal sealed class NeedSupplyReader(InventoryDbContext db) : INeedSupplyReader
{
#pragma warning disable AMS0002 // NWF D7: the «متاح / غير متاح» tags count every warehouse by design; quantities and numbers only, no stock row leaves.
    public async Task<IReadOnlyList<NeedItemSupply>> GetItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct = default)
    {
        Guid[] items = [.. itemIds.Distinct()];
        if (items.Length == 0)
        {
            return [];
        }

        List<NeedWarehouse> warehouses = await NeedStock.FamilyWarehousesAsync(db, ct);
        Guid[] ids = [.. warehouses.Select(w => w.Id)];
        Dictionary<(Guid Item, Guid Warehouse), decimal> qty = await NeedStock.FreeQtyAsync(db, items, ids, ct);
        Dictionary<(Guid Item, Guid Warehouse), int> units = await NeedStock.FreeUnitsAsync(db, items, ids, ct);
        var orders = await db.PurchaseOrderLines.AsNoTracking()
            .Where(l => items.Contains(l.ProductId))
            .Join(db.PurchaseOrders.Where(p => NeedStock.OpenOrder.Contains(p.Status)), l => l.PurchaseOrderId, p => p.Id, (l, p) => new { l.ProductId, p.Number })
            .Distinct()
            .ToListAsync(ct);

        return [.. items.Select(item =>
        {
            List<NeedWarehouseSupply> rows = [.. warehouses
                .Select(w => new NeedWarehouseSupply(w.Id, w.NameAr, qty.GetValueOrDefault((item, w.Id)), units.GetValueOrDefault((item, w.Id))))
                .Where(r => r.FreeQty != 0 || r.FreeUnits > 0)
                .OrderByDescending(r => r.FreeQty).ThenByDescending(r => r.FreeUnits).ThenBy(r => r.WarehouseNameAr, StringComparer.Ordinal).ThenBy(r => r.WarehouseId)];
            return new NeedItemSupply(
                item, Math.Max(0, rows.Sum(r => r.FreeQty)), rows.Sum(r => r.FreeUnits), rows,
                [.. orders.Where(o => o.ProductId == item).Select(o => o.Number).Order(StringComparer.Ordinal)]);
        })];
    }

    public async Task<NeedSupplyClasses> ClassifyAsync(IReadOnlyList<NeedSupplyInput> needs, CancellationToken ct = default)
    {
        var available = new HashSet<Guid>();
        var unavailable = new HashSet<Guid>();
        var buying = new HashSet<Guid>();
        var awaiting = new HashSet<Guid>();
        var partly = new HashSet<Guid>();
        Dictionary<Guid, NeedInventoryDocument> documents = [];
        if (needs.Count == 0)
        {
            return new NeedSupplyClasses(available, unavailable, buying, awaiting, partly, documents);
        }

        Guid[] needIds = [.. needs.Select(n => n.NeedId).Distinct()];
        var supply = (await GetItemsAsync([.. needs.Select(n => n.ItemId)], ct)).ToDictionary(s => s.ItemId);
        List<NeedLiveDocument> live = await NeedStock.LiveDocumentsAsync(db, needIds, ct);
        HashSet<Guid> onOrder = [.. (await NeedStock.OpenOrdersAsync(db, needIds, ct)).Select(o => o.NeedId)];

        foreach (NeedLiveDocument d in live)
        {
            // A need split across warehouses has several issues; the window shows the first by number (a Draft one first).
            if (!documents.TryGetValue(d.NeedId, out NeedInventoryDocument? kept) || d.IsDraft && !kept.IsDraft)
            {
                documents[d.NeedId] = new NeedInventoryDocument(d.NeedId, d.DocType, d.DocId, d.Number, d.Status, d.IsDraft);
            }
        }

        ILookup<Guid, NeedLiveDocument> byNeed = live.ToLookup(d => d.NeedId);
        foreach (NeedSupplyInput n in needs)
        {
            IEnumerable<NeedLiveDocument> docs = byNeed[n.NeedId];
            if (docs.Any(d => d.IsDraft))
            {
                awaiting.Add(n.NeedId);
            }

            if (docs.Any(d => d.DocType == "Lending" && d.Status == nameof(LendingStatus.PartiallyReturned)))
            {
                partly.Add(n.NeedId);
            }

            if (onOrder.Contains(n.NeedId))
            {
                buying.Add(n.NeedId);
            }

            if (docs.Any())
            {
                continue; // a need with a document is not «متاح / غير متاح» any more
            }

            NeedItemSupply? s = supply.GetValueOrDefault(n.ItemId);
            decimal free = n.Kind == "Lending" ? s?.FreeUnits ?? 0 : s?.FreeQty ?? 0;
            (free >= n.Quantity ? available : unavailable).Add(n.NeedId);
        }

        return new NeedSupplyClasses(available, unavailable, buying, awaiting, partly, documents) { Items = supply };
    }

    public async Task<IReadOnlyList<NeedInventoryDocument>> GetDocumentsAsync(IReadOnlyCollection<Guid> needIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. needIds.Distinct()];
        if (ids.Length == 0)
        {
            return [];
        }

        var issues = await db.StockDocumentItems.AsNoTracking()
            .Where(l => l.NeedId != null && ids.Contains(l.NeedId.Value))
            .Join(db.StockDocuments.Where(d => d.IsActive && !d.IsReturn && d.DocType == DocType.StockIssue), l => l.DocumentId, d => d.Id,
                (l, d) => new { NeedId = l.NeedId!.Value, d.Id, d.Number, d.Status })
            .Distinct()
            .ToListAsync(ct);
        var lendings = await db.Lendings.AsNoTracking()
            .Where(l => l.NeedId != null && ids.Contains(l.NeedId.Value))
            .Select(l => new { NeedId = l.NeedId!.Value, l.Id, l.Number, l.Status })
            .ToListAsync(ct);
        var orders = await db.PurchaseOrderNeeds.AsNoTracking()
            .Where(n => ids.Contains(n.NeedId))
            .Join(db.PurchaseOrderLines, n => n.PurchaseOrderLineId, l => l.Id, (n, l) => new { n.NeedId, l.PurchaseOrderId })
            .Join(db.PurchaseOrders, x => x.PurchaseOrderId, p => p.Id, (x, p) => new { x.NeedId, p.Id, p.Number, p.Status })
            .Distinct()
            .ToListAsync(ct);
        return [.. issues.Select(d => new NeedInventoryDocument(d.NeedId, "StockIssue", d.Id, d.Number, d.Status.ToString(), d.Status == DocStatus.Draft))
            .Concat(lendings.Select(l => new NeedInventoryDocument(l.NeedId, "Lending", l.Id, l.Number, l.Status.ToString(), l.Status == LendingStatus.Draft)))
            .Concat(orders.Select(o => new NeedInventoryDocument(o.NeedId, "PurchaseOrder", o.Id, o.Number, o.Status.ToString(), o.Status == PurchaseOrderStatus.Draft)))
            .OrderBy(d => d.Number, StringComparer.Ordinal).ThenBy(d => d.NeedId)];
    }
#pragma warning restore AMS0002
}
