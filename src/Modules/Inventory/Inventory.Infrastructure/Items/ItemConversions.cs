using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Infrastructure.Items;

/// <summary>An item's conversion data, loaded once for <see cref="UomResolver"/>.</summary>
internal sealed record ItemConversionData(Guid ItemId, Guid StockUomId, IReadOnlyDictionary<Guid, decimal> ItemUoms, IReadOnlyCollection<ConversionRow> Conversions)
{
    public Result<UomFactor> Resolve(Guid uomId) => UomResolver.Resolve(StockUomId, uomId, ItemUoms, Conversions);
}

/// <summary>INV3: the one place that reads an item's conversions; every line, test and unit list resolves through it.</summary>
internal static class ItemConversions
{
    public static async Task<IReadOnlyList<ConversionRow>> GlobalAsync(InventoryDbContext db, CancellationToken ct) =>
        await db.UomConversions.AsNoTracking().Where(c => c.IsActive)
            .Select(c => new ConversionRow(c.FromUomId, c.ToUomId, c.Factor)).ToListAsync(ct);

    public static async Task<Result<ItemConversionData>> LoadAsync(InventoryDbContext db, Guid itemId, CancellationToken ct)
    {
        Guid? stockUomId = await db.Items.AsNoTracking().Where(i => i.Id == itemId).Select(i => (Guid?)i.StockUomId).FirstOrDefaultAsync(ct);
        if (stockUomId is null)
        {
            return Result.Failure<ItemConversionData>(ProductErrors.NotFound);
        }

        Dictionary<Guid, decimal> itemUoms = await db.ItemUoms.AsNoTracking().Where(u => u.ItemId == itemId).ToDictionaryAsync(u => u.UomId, u => u.Factor, ct);
        return new ItemConversionData(itemId, stockUomId.Value, itemUoms, await GlobalAsync(db, ct));
    }

    /// <summary>Set-based: every item's data in three queries.</summary>
    public static async Task<IReadOnlyDictionary<Guid, ItemConversionData>> LoadManyAsync(InventoryDbContext db, IReadOnlyCollection<Guid> itemIds, CancellationToken ct)
    {
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).Select(i => new { i.Id, i.StockUomId }).ToListAsync(ct);
        List<ItemUom> uoms = await db.ItemUoms.AsNoTracking().Where(u => itemIds.Contains(u.ItemId)).ToListAsync(ct);
        IReadOnlyList<ConversionRow> global = await GlobalAsync(db, ct);
        return items.ToDictionary(
            i => i.Id,
            i => new ItemConversionData(i.Id, i.StockUomId, uoms.Where(u => u.ItemId == i.Id).ToDictionary(u => u.UomId, u => u.Factor), global));
    }
}

/// <summary>INV3: has stock moved for these items? Locks the stock unit (Item.UomLocked) and the lending flag
/// (Item.LendableLocked): any V3 ledger row, or any lendable unit.</summary>
internal static class ItemUsage
{
#pragma warning disable AMS0002 // INV3 P2: an org-wide master-data lock (has this item moved anywhere?) - the stock unit
    // and the lending flag are one per item, so the check must see every warehouse; only a boolean leaves.
    public static async Task<bool> HasMovementsAsync(InventoryDbContext db, IReadOnlyCollection<Guid> itemIds, CancellationToken ct) =>
        await db.StockLedgerEntries.AnyAsync(t => itemIds.Contains(t.ItemId), ct)
        || await db.LendableUnits.AnyAsync(u => itemIds.Contains(u.ProductId), ct);

    /// <summary>Has stock moved for any item whose stock unit is <paramref name="uomId"/>? (a unit's fraction flag locks then).</summary>
    public static Task<bool> UomHasMovementsAsync(InventoryDbContext db, Guid uomId, CancellationToken ct) =>
        db.Items.AnyAsync(i => i.StockUomId == uomId && db.StockLedgerEntries.Any(e => e.ItemId == i.Id), ct);

    /// <summary>KV2-RV: does a draft or in-transit document line, or an open purchase order line, name these items? Their
    /// quantities are already converted to the current stock unit.</summary>
    public static async Task<bool> HasOpenWorkAsync(InventoryDbContext db, IReadOnlyCollection<Guid> itemIds, CancellationToken ct) =>
        await db.StockDocumentItems.AnyAsync(l => itemIds.Contains(l.ItemId)
                && db.StockDocuments.Any(d => d.Id == l.DocumentId && d.IsActive
                    && (d.Status == Domain.Documents.DocStatus.Draft || d.Status == Domain.Documents.DocStatus.InTransit)), ct)
        || await db.PurchaseOrderLines.AnyAsync(l => itemIds.Contains(l.ProductId)
                && db.PurchaseOrders.Any(p => p.Id == l.PurchaseOrderId && (p.Status == Domain.Enums.PurchaseOrderStatus.Draft
                    || p.Status == Domain.Enums.PurchaseOrderStatus.InProgress || p.Status == Domain.Enums.PurchaseOrderStatus.PartiallyReceived)), ct);
#pragma warning restore AMS0002
}
