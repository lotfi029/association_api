using BuildingBlocks;
using Inventory.Contracts;
using Inventory.Domain;
using Inventory.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Infrastructure.Access;

/// <summary>
/// N2's by-id scope check, returning <c>Warehouse.NotFound</c> (404, never 403) for an id outside the
/// caller's scope. KL-A6 (2026-12-05): keepers and the kitchen-store managed-from mode are gone - for a
/// request caller (every warehouse in scope) view = the warehouse exists, operate = it exists and the caller
/// holds the inventory permission. The kitchen's stock contract still passes a narrower context (only the
/// warehouses its document names).
/// </summary>
internal static class WarehouseScopeGuard
{
    public static async Task<Result> EnsureWarehouseInScopeAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, Guid warehouseId, CancellationToken ct)
    {
        bool inScope = (warehouseContext.HasAllWarehouses || warehouseContext.ScopedWarehouseIds.Contains(warehouseId))
            && await db.Warehouses.AnyAsync(w => w.Id == warehouseId, ct);

        return inScope ? Result.Success() : Result.Failure(WarehouseErrors.NotFound);
    }

    /// <summary>For a route gated on an inventory permission alone (the caller already holds it).</summary>
    public static Task<Result> EnsureWarehouseWritableAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, Guid warehouseId, CancellationToken ct) =>
        EnsureWritableCoreAsync(db, warehouseContext, warehouseId, holdsInventoryPermission: true, ct);

    /// <summary>RV3 (INV-F3): for a route gated <c>RequireAnyPermission(Inventory.X, Kitchen.Store.Operate)</c>
    /// - the caller must hold <paramref name="inventoryPermission"/> itself to write (403
    /// <c>Warehouse.InventoryPermissionRequired</c>). Scope (404) is checked first.</summary>
    public static Task<Result> EnsureWarehouseWritableAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, Guid warehouseId,
        string inventoryPermission, CancellationToken ct) =>
        EnsureWritableCoreAsync(db, warehouseContext, warehouseId, currentUser.HasPermission(inventoryPermission), ct);

    private static async Task<Result> EnsureWritableCoreAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, Guid warehouseId, bool holdsInventoryPermission, CancellationToken ct)
    {
        bool inScope = (warehouseContext.CanOperateAllWarehouses || warehouseContext.KeptWarehouseIds.Contains(warehouseId))
            && await db.Warehouses.AnyAsync(w => w.Id == warehouseId, ct);
        if (!inScope)
        {
            return Result.Failure(WarehouseErrors.NotFound);
        }

        return holdsInventoryPermission ? Result.Success() : Result.Failure(WarehouseErrors.InventoryPermissionRequired);
    }

    /// <summary>Whether the caller may operate this warehouse, for list flags (<c>/mine</c>).</summary>
    public static bool CanOperate(IWarehouseContext warehouseContext, Guid warehouseId) =>
        warehouseContext.CanOperateAllWarehouses || warehouseContext.KeptWarehouseIds.Contains(warehouseId);
}
