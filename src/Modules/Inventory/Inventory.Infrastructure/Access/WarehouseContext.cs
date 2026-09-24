using BuildingBlocks;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Access;

/// <summary>
/// <see cref="IWarehouseContext"/>'s implementation (N2). Reads <c>inv.WarehouseKeepers</c> for
/// the caller once per request and caches the result for the rest of it - the same per-request
/// caching shape as Hr's own <c>EmployeeContext</c>, minus the security-stamp-heartbeat cache
/// WBF's thick client needs and this API does not (see this interface's own doc comment).
/// </summary>
internal sealed class WarehouseContext(InventoryDbContext db, ICurrentUser currentUser) : IWarehouseContext
{
    private List<Guid>? _keptWarehouseIds;

    public IReadOnlyCollection<Guid> KeptWarehouseIds => _keptWarehouseIds ??= LoadKeptWarehouseIds();

    public bool HasAllWarehouses => currentUser.HasPermission(InventoryPermissions.Stock.ViewAllWarehouses);

    public bool CanOperateAllWarehouses => currentUser.HasPermission(InventoryPermissions.Warehouses.OperateAll);

    private List<Guid> LoadKeptWarehouseIds()
    {
        if (!Guid.TryParse(currentUser.UserId, out Guid employeeId))
        {
            return [];
        }

        return db.WarehouseKeepers
            .Where(k => k.EmployeeId == employeeId)
            .Select(k => k.WarehouseId)
            .ToList();
    }
}
