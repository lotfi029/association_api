using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Inventory.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

internal sealed class ProductDirectory(InventoryDbContext db) : IProductDirectory
{
    public async Task<IReadOnlyList<ProductRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        await db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Join(db.UnitsOfMeasure, p => p.UnitOfMeasureId, u => u.Id, (p, u) => new ProductRef(
                p.Id, p.Sku, p.NameAr, p.NameEn, p.IsActive, u.Id, u.NameAr, u.AllowsFractions))
            .ToListAsync(ct);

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

        return await products
            .OrderBy(p => p.NameAr).ThenBy(p => p.Id)
            .Take(take)
            .Join(db.UnitsOfMeasure, p => p.UnitOfMeasureId, u => u.Id, (p, u) => new ProductRef(
                p.Id, p.Sku, p.NameAr, p.NameEn, p.IsActive, u.Id, u.NameAr, u.AllowsFractions))
            .ToListAsync(ct);
    }
}
