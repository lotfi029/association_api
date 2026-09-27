using Inventory.Contracts;
using Inventory.Domain;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Infrastructure.Access;

/// <summary>
/// N2's by-id scope check - "is this warehouse in the caller's scope", returning <c>Warehouse.NotFound</c>
/// (404, never 403) for an out-of-scope id, matching HR's <c>ScopeGuard</c>. Every inventory handler
/// already calls it, which makes it the one place KS-A1's kitchen-store access rule (S7) lives.
/// <para>
/// <b>View</b> (<see cref="EnsureWarehouseInScopeAsync"/>): <c>Inventory.Stock.ViewAllWarehouses</c>,
/// or the warehouse is in <see cref="IWarehouseContext.ScopedWarehouseIds"/> - kept, or a kitchen store
/// the caller sees from the kitchen side.
/// </para>
/// <para>
/// <b>Operate</b> (<see cref="EnsureWarehouseWritableAsync"/>): a main warehouse is unchanged - kept, or
/// <c>Inventory.Warehouses.OperateAll</c>. A kitchen store has two sides: the INVENTORY side (kept or
/// OperateAll) may operate only when the <c>KitchenStoreManagedFrom</c> setting is <c>Inventory</c> or
/// <c>Both</c>; the KITCHEN side (<see cref="IWarehouseContext.KitchenSideOperableStoreIds"/>) only when it
/// is <c>Kitchen</c> or <c>Both</c>. A caller on a blocked side gets 403
/// <c>Warehouse.ManagedFromOtherModule</c>, naming the managing module; a caller on neither side gets the
/// usual 404.
/// </para>
/// </summary>
internal static class WarehouseScopeGuard
{
    public static async Task<Result> EnsureWarehouseInScopeAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, Guid warehouseId, CancellationToken ct)
    {
        bool inScope = warehouseContext.HasAllWarehouses
            ? await db.Warehouses.AnyAsync(w => w.Id == warehouseId, ct)
            : warehouseContext.ScopedWarehouseIds.Contains(warehouseId)
                && await db.Warehouses.AnyAsync(w => w.Id == warehouseId, ct);

        return inScope ? Result.Success() : Result.Failure(WarehouseErrors.NotFound);
    }

    public static async Task<Result> EnsureWarehouseWritableAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, Guid warehouseId, CancellationToken ct)
    {
        var warehouse = await db.Warehouses.Where(w => w.Id == warehouseId).Select(w => new { w.KitchenId }).FirstOrDefaultAsync(ct);
        if (warehouse is null)
        {
            return Result.Failure(WarehouseErrors.NotFound);
        }

        bool inventorySide = warehouseContext.KeptWarehouseIds.Contains(warehouseId) || warehouseContext.CanOperateAllWarehouses;
        if (warehouse.KitchenId is null)
        {
            return inventorySide ? Result.Success() : Result.Failure(WarehouseErrors.NotFound);
        }

        bool kitchenSide = warehouseContext.KitchenSideOperableStoreIds.Contains(warehouseId);
        if (!inventorySide && !kitchenSide)
        {
            return Result.Failure(WarehouseErrors.NotFound);
        }

        KitchenStoreManagedFrom mode = await ManagedFromAsync(db, ct);
        return CanOperate(mode, inventorySide, kitchenSide)
            ? Result.Success()
            : Result.Failure(WarehouseErrors.ManagedFromOtherModule(mode == KitchenStoreManagedFrom.Kitchen ? "Module.Kitchen" : "Module.Inventory"));
    }

    /// <summary>The live <c>Inventory.KitchenStoreManagedFrom</c> value (default <c>Kitchen</c>).</summary>
    public static Task<KitchenStoreManagedFrom> ManagedFromAsync(InventoryDbContext db, CancellationToken ct) =>
        InventorySettingsReader.GetEnumAsync(db, SettingKeys.KitchenStoreManagedFrom, KitchenStoreManagedFrom.Kitchen, ct);

    /// <summary>S7's mode rule for a kitchen store, given which sides the caller is on.</summary>
    public static bool CanOperate(KitchenStoreManagedFrom mode, bool inventorySide, bool kitchenSide) => mode switch
    {
        KitchenStoreManagedFrom.Kitchen => kitchenSide,
        KitchenStoreManagedFrom.Inventory => inventorySide,
        _ => inventorySide || kitchenSide,
    };

    /// <summary>Whether the caller may operate this warehouse, for list flags (<c>/mine</c>, the overview).</summary>
    public static bool CanOperate(IWarehouseContext warehouseContext, Guid warehouseId, bool isKitchenStore, KitchenStoreManagedFrom mode)
    {
        bool inventorySide = warehouseContext.KeptWarehouseIds.Contains(warehouseId) || warehouseContext.CanOperateAllWarehouses;
        return isKitchenStore
            ? CanOperate(mode, inventorySide, warehouseContext.KitchenSideOperableStoreIds.Contains(warehouseId))
            : inventorySide;
    }
}
