using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Domain.Lending;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Needs;

/// <summary>NWF N2: the set-based reads the presses and the supply reader share - free quantity (actual − Draft issues, the
/// stock unit), free lendable units (Available, not damaged), the needs' live documents and their open purchase orders.
/// <b>AMS0002:</b> each method reads exactly the warehouses its caller passes (the press: the caller's writable ones, O3;
/// the supply reader: every warehouse that can issue to a family, D7).</summary>
internal static class NeedStock
{
    public static readonly PurchaseOrderStatus[] OpenOrder = [PurchaseOrderStatus.Draft, PurchaseOrderStatus.InProgress, PurchaseOrderStatus.PartiallyReceived];

    /// <summary>The warehouses a family issue can come from: active and not a kitchen store.</summary>
#pragma warning disable AMS0002 // NWF D7: the list of family-issuable warehouses; ids, names and codes only - the caller narrows it.
    public static Task<List<NeedWarehouse>> FamilyWarehousesAsync(InventoryDbContext db, CancellationToken ct) =>
        db.Warehouses.AsNoTracking().Where(w => w.IsActive && !w.IsKitchenStore)
            .OrderBy(w => w.Code).ThenBy(w => w.Id)
            .Select(w => new NeedWarehouse(w.Id, w.NameAr, w.Code, w.WarehouseType == WarehouseType.Main))
            .ToListAsync(ct);

    public static async Task<Dictionary<(Guid Item, Guid Warehouse), decimal>> FreeQtyAsync(
        InventoryDbContext db, IReadOnlyCollection<Guid> items, IReadOnlyCollection<Guid> warehouses, CancellationToken ct)
    {
        if (items.Count == 0 || warehouses.Count == 0)
        {
            return [];
        }

        var balances = await db.StockBalances.AsNoTracking()
            .Where(b => items.Contains(b.ItemId) && warehouses.Contains(b.WarehouseId))
            .Select(b => new { b.ItemId, b.WarehouseId, b.ActualQty })
            .ToListAsync(ct);
        var drafts = await (
            from d in db.StockDocuments.AsNoTracking()
            join i in db.StockDocumentItems.AsNoTracking() on d.Id equals i.DocumentId
            where d.IsActive && d.DocType == DocType.StockIssue && d.Status == DocStatus.Draft && !d.IsReturn
                && d.SourceWarehouseId != null && warehouses.Contains(d.SourceWarehouseId.Value) && items.Contains(i.ItemId)
            group i by new { i.ItemId, WarehouseId = d.SourceWarehouseId!.Value } into g
            select new { g.Key.ItemId, g.Key.WarehouseId, Qty = g.Sum(x => x.StockQty) }).ToListAsync(ct);

        Dictionary<(Guid, Guid), decimal> free = [];
        foreach (var b in balances)
        {
            free[(b.ItemId, b.WarehouseId)] = b.ActualQty;
        }

        foreach (var d in drafts)
        {
            free[(d.ItemId, d.WarehouseId)] = free.GetValueOrDefault((d.ItemId, d.WarehouseId)) - d.Qty;
        }

        return free;
    }

    public static async Task<Dictionary<(Guid Item, Guid Warehouse), int>> FreeUnitsAsync(
        InventoryDbContext db, IReadOnlyCollection<Guid> items, IReadOnlyCollection<Guid> warehouses, CancellationToken ct)
    {
        if (items.Count == 0 || warehouses.Count == 0)
        {
            return [];
        }

        var rows = await db.LendableUnits.AsNoTracking()
            .Where(u => items.Contains(u.ProductId) && u.WarehouseId != null && warehouses.Contains(u.WarehouseId.Value)
                && u.Status == LendableUnitStatus.Available && u.Condition != UnitCondition.Damaged)
            .GroupBy(u => new { u.ProductId, WarehouseId = u.WarehouseId!.Value })
            .Select(g => new { g.Key.ProductId, g.Key.WarehouseId, Count = g.Count() })
            .ToListAsync(ct);
        return rows.ToDictionary(r => (r.ProductId, r.WarehouseId), r => r.Count);
    }

    /// <summary>The needs' live Inventory documents: issue lines of an active (not deleted) Draft or Submitted issue, and
    /// lendings that are not Cancelled. PO rows are not live (06).</summary>
    public static async Task<List<NeedLiveDocument>> LiveDocumentsAsync(InventoryDbContext db, IReadOnlyCollection<Guid> needIds, CancellationToken ct)
    {
        if (needIds.Count == 0)
        {
            return [];
        }

        List<NeedLiveDocument> issues = await db.StockDocumentItems.AsNoTracking()
            .Where(l => l.NeedId != null && needIds.Contains(l.NeedId.Value))
            .Join(db.StockDocuments.Where(d => d.IsActive && !d.IsReturn && d.DocType == DocType.StockIssue
                    && (d.Status == DocStatus.Draft || d.Status == DocStatus.Submitted)),
                l => l.DocumentId, d => d.Id,
                (l, d) => new NeedLiveDocument(l.NeedId!.Value, "StockIssue", d.Id, d.Number, d.Status == DocStatus.Draft ? "Draft" : "Submitted", d.Status == DocStatus.Draft))
            .Distinct()
            .ToListAsync(ct);
        List<NeedLiveDocument> lendings = await db.Lendings.AsNoTracking()
            .Where(l => l.NeedId != null && needIds.Contains(l.NeedId.Value) && l.Status != LendingStatus.Cancelled)
            .Select(l => new NeedLiveDocument(l.NeedId!.Value, "Lending", l.Id, l.Number, l.Status.ToString(), l.Status == LendingStatus.Draft))
            .ToListAsync(ct);
        return [.. issues.Concat(lendings).OrderBy(d => d.Number, StringComparer.Ordinal)];
    }

    /// <summary>The open purchase orders (Draft, InProgress, PartiallyReceived) made for these needs.</summary>
    public static async Task<List<(Guid NeedId, string Number)>> OpenOrdersAsync(InventoryDbContext db, IReadOnlyCollection<Guid> needIds, CancellationToken ct)
    {
        if (needIds.Count == 0)
        {
            return [];
        }

        var rows = await db.PurchaseOrderNeeds.AsNoTracking()
            .Where(n => needIds.Contains(n.NeedId))
            .Join(db.PurchaseOrderLines, n => n.PurchaseOrderLineId, l => l.Id, (n, l) => new { n.NeedId, l.PurchaseOrderId })
            .Join(db.PurchaseOrders.Where(p => OpenOrder.Contains(p.Status)), x => x.PurchaseOrderId, p => p.Id, (x, p) => new { x.NeedId, p.Number })
            .Distinct()
            .ToListAsync(ct);
        return [.. rows.Select(r => (r.NeedId, r.Number)).OrderBy(r => r.Number, StringComparer.Ordinal)];
    }
#pragma warning restore AMS0002
}

/// <summary>A family-issuable warehouse. <see cref="IsMain"/>: the O1 default for «شراء» is the first main one by code.</summary>
internal sealed record NeedWarehouse(Guid Id, string NameAr, string Code, bool IsMain);

internal sealed record NeedLiveDocument(Guid NeedId, string DocType, Guid DocId, string Number, string Status, bool IsDraft);
