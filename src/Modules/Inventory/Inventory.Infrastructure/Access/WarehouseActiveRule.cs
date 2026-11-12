using Inventory.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Infrastructure.Access;

/// <summary>
/// RVF (review: writes into an inactive warehouse): the ONE rule that stock never moves into or out of an inactive warehouse,
/// and no new document is written against one - 409 <c>Warehouse.Inactive</c>. Called by every path that writes stock or a
/// document naming a warehouse (stock entry submit and receive, count submit, lending, retirement, purchase orders). Never
/// inside <see cref="WarehouseScopeGuard"/>: reads, history and cancels must still work on an inactive warehouse.
/// </summary>
internal static class WarehouseActiveRule
{
    public static async Task<Result> EnsureActiveAsync(InventoryDbContext db, IEnumerable<Guid?> warehouseIds, CancellationToken ct)
    {
        Guid[] wanted = [.. warehouseIds.OfType<Guid>().Distinct()];
        if (wanted.Length == 0)
        {
            return Result.Success();
        }

        int active = await db.Warehouses.CountAsync(w => wanted.Contains(w.Id) && w.IsActive, ct);
        return active == wanted.Length ? Result.Success() : Result.Failure(WarehouseErrors.Inactive);
    }

    public static Task<Result> EnsureActiveAsync(InventoryDbContext db, Guid warehouseId, CancellationToken ct) =>
        EnsureActiveAsync(db, [warehouseId], ct);
}
