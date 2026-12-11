using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure;

/// <summary>KLF (M6): the default kitchen warehouse check for Inventory's deactivation.</summary>
internal sealed class KitchenWarehouseReader(KitchenDbContext db) : IKitchenWarehouseReader
{
    public Task<bool> IsDefaultAsync(Guid warehouseId, CancellationToken ct = default) =>
        db.KitchenWarehouses.AsNoTracking().AnyAsync(k => k.WarehouseId == warehouseId && k.IsDefault && k.IsActive, ct);

    public Task<bool> IsKitchenWarehouseAsync(Guid warehouseId, CancellationToken ct = default) =>
        db.KitchenWarehouses.AsNoTracking().AnyAsync(k => k.WarehouseId == warehouseId && k.IsActive, ct);

    public async Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken ct = default) =>
        await db.KitchenWarehouses.AsNoTracking().Where(k => k.IsActive).Select(k => k.WarehouseId).Distinct().ToListAsync(ct);
}
