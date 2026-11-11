using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Inventory.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

internal sealed class ProductDirectory(InventoryDbContext db) : IProductDirectory
{
    public async Task<IReadOnlyList<ProductRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        await WithDefaultUnit(db.Products.AsNoTracking().Where(p => ids.Contains(p.Id))).ToListAsync(ct);

    public async Task<IReadOnlyList<ProductRef>> SearchAsync(string? search, int take, bool activeOnly, CancellationToken ct = default)
    {
        IQueryable<Product> products = db.Products.AsNoTracking();
        if (activeOnly)
        {
            products = products.Where(p => p.IsActive);
        }

        string? pattern = LikePattern.Contains(search);
        if (pattern is not null)
        {
            products = products.Where(p =>
                EF.Functions.ILike(p.Sku, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(p.NameAr, pattern, LikePattern.EscapeChar));
        }

        return await WithDefaultUnit(products.OrderBy(p => p.NameAr).ThenBy(p => p.Id).Take(take)).ToListAsync(ct);
    }

    /// <summary>UOM: a LEFT join - a product with no default unit still resolves (HasUnit false), never disappears.</summary>
    private IQueryable<ProductRef> WithDefaultUnit(IQueryable<Product> products) =>
        from p in products
        join u in db.UnitsOfMeasure on p.UnitOfMeasureId equals (Guid?)u.Id into units
        from u in units.DefaultIfEmpty()
        select new ProductRef(
            p.Id, p.Sku, p.NameAr, p.IsActive,
            u != null ? u.Id : Guid.Empty, u != null ? u.NameAr : string.Empty, u != null && u.AllowsFractions, u != null);
}
