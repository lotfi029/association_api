using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Items;
using Inventory.Domain.Documents;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Items;

/// <summary>J (R2): an item's levels per warehouse, set-based (one query per figure), narrowed by the caller's warehouse scope
/// on every watched set. A warehouse appears when it holds, reserves, expects or has a minimum for the item.</summary>
internal sealed class GetItemStockLevelsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetItemStockLevelsQuery, IReadOnlyList<ItemStockLevel>>
{
    public async Task<Result<IReadOnlyList<ItemStockLevel>>> HandleAsync(GetItemStockLevelsQuery query, CancellationToken ct = default)
    {
        Item? item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == query.ItemId, ct);
        if (item is null)
        {
            return Result.Failure<IReadOnlyList<ItemStockLevel>>(ProductErrors.NotFound);
        }

        // INV3-UA (U11): a template's variants are summed per stock unit, never across units.
        Dictionary<Guid, Guid> unitOf = await db.Items.Where(i => i.Id == item.Id || i.VariantOfId == item.Id)
            .ToDictionaryAsync(i => i.Id, i => i.StockUomId, ct);
        List<Guid> itemIds = [.. unitOf.Keys];

        Dictionary<(Guid, Guid), decimal> onHand = (await db.StockBalances.ApplyWarehouseScope(warehouseContext)
                .Where(b => itemIds.Contains(b.ItemId)).Select(b => new { b.WarehouseId, b.ItemId, b.ActualQty }).ToListAsync(ct))
            .GroupBy(b => (b.WarehouseId, unitOf[b.ItemId])).ToDictionary(g => g.Key, g => g.Sum(b => b.ActualQty));

        IQueryable<StockDocument> docs = db.StockDocuments.ApplyWarehouseScope(warehouseContext);
        var lines = await docs
            .Where(d => d.Status == DocStatus.Draft && (d.DocType == DocType.StockIssue || d.DocType == DocType.StockTransfer) && d.SourceWarehouseId != null
                || d.Status == DocStatus.InTransit && d.DocType == DocType.StockTransfer && d.TargetWarehouseId != null)
            .Join(db.StockDocumentItems.Where(l => itemIds.Contains(l.ItemId)), d => d.Id, l => l.DocumentId,
                (d, l) => new { d.Status, d.SourceWarehouseId, d.TargetWarehouseId, l.ItemId, l.StockQty })
            .ToListAsync(ct);
        var reserved = lines.Where(l => l.Status == DocStatus.Draft)
            .GroupBy(l => (l.SourceWarehouseId!.Value, unitOf[l.ItemId])).ToDictionary(g => g.Key, g => g.Sum(l => l.StockQty));
        var inTransit = lines.Where(l => l.Status == DocStatus.InTransit)
            .GroupBy(l => (l.TargetWarehouseId!.Value, unitOf[l.ItemId])).ToDictionary(g => g.Key, g => g.Sum(l => l.StockQty));

        var poLines = await db.PurchaseOrders.ApplyWarehouseScope(warehouseContext)
            .Where(p => p.Status == Domain.Enums.PurchaseOrderStatus.Draft || p.Status == Domain.Enums.PurchaseOrderStatus.KitchenApproved || p.Status == Domain.Enums.PurchaseOrderStatus.Sent
                || p.Status == Domain.Enums.PurchaseOrderStatus.PartiallyReceived)
            .Join(db.PurchaseOrderLines.Where(l => itemIds.Contains(l.ProductId)), p => p.Id, l => l.PurchaseOrderId,
                (p, l) => new { p.WarehouseId, l.ProductId, l.Quantity, l.ReceivedQuantity, l.ConversionFactor })
            .ToListAsync(ct);
        var onOrder = poLines.GroupBy(l => (l.WarehouseId, unitOf[l.ProductId]))
            .ToDictionary(g => g.Key, g => g.Sum(l => Math.Max(0, l.Quantity - l.ReceivedQuantity) * l.ConversionFactor));

        Dictionary<(Guid, Guid), decimal> minimum = (await db.ItemReorderLevels.Where(r => itemIds.Contains(r.ItemId))
                .Select(r => new { r.WarehouseId, r.ItemId, r.MinQty }).ToListAsync(ct))
            .Where(r => warehouseContext.HasAllWarehouses || warehouseContext.ScopedWarehouseIds.Contains(r.WarehouseId))
            .GroupBy(r => (r.WarehouseId, unitOf[r.ItemId])).ToDictionary(g => g.Key, g => g.Sum(r => r.MinQty));

        HashSet<(Guid Warehouse, Guid Unit)> keys = [.. onHand.Keys, .. reserved.Keys, .. inTransit.Keys, .. onOrder.Keys, .. minimum.Keys];
        Guid[] warehouseIds = [.. keys.Select(k => k.Warehouse).Distinct()];
        Guid[] unitIds = [.. keys.Select(k => k.Unit).Distinct()];
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => warehouseIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, w => new { w.Code, w.NameAr, w.KitchenId }, ct);
        Dictionary<Guid, string> unitNames = await db.UnitsOfMeasure.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NameAr, ct);

        List<ItemStockLevel> rows = [.. keys.Where(k => warehouses.ContainsKey(k.Warehouse))
            .Select(k =>
            {
                var w = warehouses[k.Warehouse];
                decimal have = onHand.GetValueOrDefault(k), res = reserved.GetValueOrDefault(k);
                decimal transit = inTransit.GetValueOrDefault(k), order = onOrder.GetValueOrDefault(k);
                decimal? min = minimum.TryGetValue(k, out decimal m) ? m : null;
                decimal projected = have - res + transit + order;
                return new ItemStockLevel(k.Warehouse, w.Code, w.NameAr, w.KitchenId is not null, have, res, transit, order, min, projected,
                    min is { } floor && have < floor, k.Unit, unitNames.GetValueOrDefault(k.Unit));
            })
            .OrderBy(r => r.IsKitchenStore).ThenBy(r => r.WarehouseCode, StringComparer.Ordinal).ThenBy(r => r.UomNameAr, StringComparer.Ordinal)];
        return Result.Success<IReadOnlyList<ItemStockLevel>>(rows);
    }
}

/// <summary>J (R4): what is linked to an item, counted inside the caller's warehouse scope (documents by type, open purchase
/// orders, lending units) plus its own master data (variants, minimum levels).</summary>
internal sealed class GetItemConnectionsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetItemConnectionsQuery, IReadOnlyList<ItemConnection>>
{
    public async Task<Result<IReadOnlyList<ItemConnection>>> HandleAsync(GetItemConnectionsQuery query, CancellationToken ct = default)
    {
        if (!await db.Items.AnyAsync(i => i.Id == query.ItemId, ct))
        {
            return Result.Failure<IReadOnlyList<ItemConnection>>(ProductErrors.NotFound);
        }

        List<Guid> itemIds = await db.Items.Where(i => i.Id == query.ItemId || i.VariantOfId == query.ItemId).Select(i => i.Id).ToListAsync(ct);
        var byType = await db.StockDocuments.ApplyWarehouseScope(warehouseContext)
            .Where(d => d.IsActive && d.Status != DocStatus.Cancelled
                && db.StockDocumentItems.Any(l => l.DocumentId == d.Id && itemIds.Contains(l.ItemId)))
            .GroupBy(d => d.DocType).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        int openOrders = await db.PurchaseOrders.ApplyWarehouseScope(warehouseContext)
            .Where(p => (p.Status == Domain.Enums.PurchaseOrderStatus.Draft || p.Status == Domain.Enums.PurchaseOrderStatus.KitchenApproved || p.Status == Domain.Enums.PurchaseOrderStatus.Sent
                    || p.Status == Domain.Enums.PurchaseOrderStatus.PartiallyReceived)
                && db.PurchaseOrderLines.Any(l => l.PurchaseOrderId == p.Id && itemIds.Contains(l.ProductId)))
            .CountAsync(ct);
        int units = await db.LendableUnits.ApplyWarehouseScope(db, warehouseContext).CountAsync(u => itemIds.Contains(u.ProductId), ct);
        int variants = itemIds.Count - 1;
        int minimums = await db.ItemReorderLevels.CountAsync(r => itemIds.Contains(r.ItemId), ct);

        List<ItemConnection> rows = [];
        foreach (DocType t in Enum.GetValues<DocType>())
        {
            rows.Add(new ItemConnection(t.ToString(), byType.FirstOrDefault(x => x.Key == t)?.Count ?? 0));
        }

        rows.Add(new ItemConnection("PurchaseOrder", openOrders));
        rows.Add(new ItemConnection("LendableUnit", units));
        rows.Add(new ItemConnection("Variant", variants));
        rows.Add(new ItemConnection("ReorderLevel", minimums));
        return Result.Success<IReadOnlyList<ItemConnection>>(rows);
    }
}
