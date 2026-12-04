using Inventory.Contracts;
using Inventory.Domain.Enums;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>Kitchen's read of the warehouse list (B1). KS-A1 (S2): the parameterless overload keeps
/// every warehouse (its original meaning, for callers that resolve names); the <c>kind</c> overload
/// is the lookup filter, Main by default.</summary>
internal sealed class WarehouseDirectory(InventoryDbContext db) : IWarehouseDirectory
{
    public Task<IReadOnlyList<WarehouseRef>> GetAllAsync(CancellationToken ct = default) => GetAllAsync(nameof(WarehouseKind.All), ct);

    public async Task<IReadOnlyList<WarehouseRef>> GetAllAsync(string? kind, CancellationToken ct = default)
    {
        IQueryable<Domain.Warehouses.Warehouse> warehouses = db.Warehouses.AsNoTracking();
        warehouses = WarehouseKinds.Parse(kind) switch
        {
            WarehouseKind.Main => warehouses.Where(w => !w.IsKitchenStore),
            WarehouseKind.Kitchen => warehouses.Where(w => w.IsKitchenStore),
            _ => warehouses,
        };

        return await warehouses
            .OrderBy(w => w.Code).ThenBy(w => w.Id)
            .Select(w => new WarehouseRef(w.Id, w.Code, w.NameAr, w.IsActive, w.IsKitchenStore))
            .ToListAsync(ct);
    }
}
