using Inventory.Contracts;
using Inventory.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Infrastructure.Access;

/// <summary>
/// The Inventory analogue of Hr's <c>ScopeGuard.EnsureInScopeAsync</c> - a by-id write path that
/// needs a second, tracked fetch calls this instead of chaining <c>ApplyWarehouseScope</c> inline.
/// Checks the warehouse itself, not one of the seven <c>ApplyWarehouseScope</c>-scoped entities -
/// a warehouse's own id IS the scope unit, so this is a membership test against
/// <see cref="IWarehouseContext.KeptWarehouseIds"/> (or "does it exist at all", when the caller
/// holds all-warehouse access), not a query narrowed by someone else's warehouse column.
/// <para>
/// <b><c>NotFound</c>, never <c>Forbidden</c></b> - matches Hr's own reasoning: a warehouse
/// outside scope must be indistinguishable from one that does not exist.
/// </para>
/// </summary>
internal static class WarehouseScopeGuard
{
    public static async Task<Result> EnsureWarehouseInScopeAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, Guid warehouseId, CancellationToken ct)
    {
        bool inScope = warehouseContext.HasAllWarehouses
            ? await db.Warehouses.AnyAsync(w => w.Id == warehouseId, ct)
            : warehouseContext.KeptWarehouseIds.Contains(warehouseId)
                && await db.Warehouses.AnyAsync(w => w.Id == warehouseId, ct);

        return inScope ? Result.Success() : Result.Failure(WarehouseErrors.NotFound);
    }

    /// <summary>INV-FIX-1/H2/D2. The WRITE-side gate - every command handler that confirms,
    /// dispatches, receives, adjusts, or otherwise changes a warehouse's stock or documents calls
    /// this instead of <see cref="EnsureWarehouseInScopeAsync"/>. A keeper of the warehouse can
    /// always write to it regardless of <see cref="IWarehouseContext.HasAllWarehouses"/>; a
    /// non-keeper needs <see cref="IWarehouseContext.CanOperateAllWarehouses"/>, never
    /// <c>HasAllWarehouses</c> alone - that permission is read-only (see its own doc comment).
    /// <c>NotFound</c>, never <c>Forbidden</c>, matching <see cref="EnsureWarehouseInScopeAsync"/>'s
    /// own reasoning.</summary>
    public static async Task<Result> EnsureWarehouseWritableAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, Guid warehouseId, CancellationToken ct)
    {
        bool canWriteThere = warehouseContext.KeptWarehouseIds.Contains(warehouseId) || warehouseContext.CanOperateAllWarehouses;
        bool writable = canWriteThere && await db.Warehouses.AnyAsync(w => w.Id == warehouseId, ct);

        return writable ? Result.Success() : Result.Failure(WarehouseErrors.NotFound);
    }
}
