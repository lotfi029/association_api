using Inventory.Contracts;
using Inventory.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

internal sealed class ProductDirectory(InventoryDbContext db) : IProductDirectory
{
    public async Task<IReadOnlyList<ProductRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        await db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => new ProductRef(p.Id, p.Sku, p.NameAr, p.NameEn, p.IsActive))
            .ToListAsync(ct);
}
