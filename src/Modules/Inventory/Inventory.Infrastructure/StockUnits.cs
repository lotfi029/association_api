using Inventory.Domain.Stock;

namespace Inventory.Infrastructure;

/// <summary>UOM: a balance is per (product, unit) - the unit lives on the batch. Minimum-stock levels, kitchen availability and
/// the kitchen store's low-stock count are in the product's DEFAULT unit, so they sum only the stock rows of that unit
/// (a product with no default unit has none).</summary>
internal static class StockUnits
{
    public static IQueryable<Stock> InDefaultUnit(this IQueryable<Stock> stock, InventoryDbContext db) =>
        stock.Where(s => db.ProductBatches.Any(b => b.Id == s.BatchId
            && db.Products.Any(p => p.Id == s.ProductId && p.UnitOfMeasureId == b.UnitOfMeasureId)));
}
