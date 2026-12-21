using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Inventory.Domain.Items;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

internal sealed class ProductDirectory(InventoryDbContext db) : IProductDirectory
{
    public async Task<IReadOnlyList<ProductRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        await WithDefaultUnit(db.Items.AsNoTracking().Where(p => ids.Contains(p.Id))).ToListAsync(ct);

    public async Task<IReadOnlyList<ProductRef>> SearchAsync(string? search, int take, bool activeOnly, CancellationToken ct = default)
    {
        IQueryable<Item> products = db.Items.AsNoTracking();
        if (activeOnly)
        {
            products = products.Where(p => p.IsActive);
        }

        string? pattern = LikePattern.Contains(search);
        if (pattern is not null)
        {
            products = products.Where(p =>
                EF.Functions.ILike(p.Code, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(p.NameAr, pattern, LikePattern.EscapeChar));
        }

        return await WithDefaultUnit(products.OrderBy(p => p.NameAr).ThenBy(p => p.Id).Take(take)).ToListAsync(ct);
    }

    /// <summary>UOM: a LEFT join - a product with no default unit still resolves (HasUnit false), never disappears.</summary>
    private IQueryable<ProductRef> WithDefaultUnit(IQueryable<Item> products) =>
        from p in products
        join u in db.UnitsOfMeasure on p.StockUomId equals u.Id
        select new ProductRef(
            p.Id, p.Code, p.NameAr, p.IsActive, u.Id, u.NameAr, u.AllowsFractions, true, p.IsTemplate, p.VariantOfId, p.StockUomId,
            p.IsLendable); // NWF (D2): the need's kind - Lending for a lendable item, else Issue
}
