using BuildingBlocks;
using Inventory.Contracts;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Access;

/// <summary>N2. Per-request, lazy: the caller's kept warehouses are read once. KS-A1 (S7) adds the
/// kitchen-store side: the kitchen stores (warehouses with a <c>KitchenId</c>) are read once, and the
/// caller's kitchen scope comes from Kitchen's own <see cref="IKitchenContext"/> (Kitchen.Contracts,
/// already referenced) - synchronous, like this class's own read, so no async-over-sync is needed.</summary>
internal sealed class WarehouseContext(InventoryDbContext db, ICurrentUser currentUser, IKitchenContext kitchenContext) : IWarehouseContext
{
    private List<Guid>? _keptWarehouseIds;
    private List<(Guid Id, Guid KitchenId)>? _kitchenStores;
    private List<Guid>? _scopedWarehouseIds;
    private List<Guid>? _kitchenSideOperableStoreIds;

    public IReadOnlyCollection<Guid> KeptWarehouseIds => _keptWarehouseIds ??= LoadKeptWarehouseIds();

    public bool HasAllWarehouses => currentUser.HasPermission(InventoryPermissions.Stock.ViewAllWarehouses);

    public bool CanOperateAllWarehouses => currentUser.HasPermission(InventoryPermissions.Warehouses.OperateAll);

    public IReadOnlyCollection<Guid> ScopedWarehouseIds => _scopedWarehouseIds ??= [.. KeptWarehouseIds.Union(KitchenSideViewableStoreIds())];

    public IReadOnlyCollection<Guid> KitchenSideOperableStoreIds => _kitchenSideOperableStoreIds ??= LoadKitchenSideOperableStoreIds();

    private List<Guid> KitchenSideViewableStoreIds()
    {
        if (!currentUser.HasPermission(KitchenPermissions.Store.View))
        {
            return [];
        }

        return [.. KitchenStores()
            .Where(s => kitchenContext.HasAllKitchens || kitchenContext.StaffedKitchenIds.Contains(s.KitchenId))
            .Select(s => s.Id)];
    }

    private List<Guid> LoadKitchenSideOperableStoreIds()
    {
        if (kitchenContext.CanOperateAllKitchens)
        {
            return [.. KitchenStores().Select(s => s.Id)];
        }

        if (!currentUser.HasPermission(KitchenPermissions.Store.Operate))
        {
            return [];
        }

        return [.. KitchenStores().Where(s => kitchenContext.StaffedKitchenIds.Contains(s.KitchenId)).Select(s => s.Id)];
    }

    private List<(Guid Id, Guid KitchenId)> KitchenStores() => _kitchenStores ??= [.. db.Warehouses
        .Where(w => w.KitchenId != null)
        .Select(w => new { w.Id, KitchenId = w.KitchenId!.Value })
        .AsEnumerable()
        .Select(w => (w.Id, w.KitchenId))];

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
