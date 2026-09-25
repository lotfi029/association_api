using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

internal sealed class WarehouseDirectory(InventoryDbContext db) : IWarehouseDirectory
{
    public async Task<IReadOnlyList<WarehouseRef>> GetAllAsync(CancellationToken ct = default) =>
        await db.Warehouses.AsNoTracking()
            .OrderBy(w => w.Code).ThenBy(w => w.Id)
            .Select(w => new WarehouseRef(w.Id, w.Code, w.NameAr, w.IsActive))
            .ToListAsync(ct);
}
