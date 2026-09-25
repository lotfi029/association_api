using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Warehouses;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

/// <summary>
/// B1 (G3), redesigned per the plan review's B1-4 correction - not a bare <c>{ids[]}</c> read.
/// One database read (names/codes must come from <c>inv.Warehouses</c>, not just ids off
/// <see cref="IWarehouseContext"/>): when <see cref="IWarehouseContext.HasAllWarehouses"/> is true,
/// every ACTIVE warehouse; otherwise only the warehouses the caller keeps
/// (<see cref="IWarehouseContext.KeptWarehouseIds"/>), active OR inactive - a keeper of a now-
/// deactivated warehouse should still see it in their own scope list. <c>Warehouse</c> is not one
/// of AMS0002's own watched types (<c>ScopeAnalyzer.ScopedSetTypeNames</c>), so this needs no
/// suppression pragma. Bare <c>.RequireAuthorization()</c> - any authenticated caller, no specific
/// permission.
/// </summary>
internal sealed class GetMyWarehouseScopeHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetMyWarehouseScopeQuery, MyWarehouseScope>
{
    public async Task<Result<MyWarehouseScope>> HandleAsync(GetMyWarehouseScopeQuery query, CancellationToken ct = default)
    {
        IQueryable<Warehouse> warehouses = warehouseContext.HasAllWarehouses
            ? db.Warehouses.Where(w => w.IsActive)
            : db.Warehouses.Where(w => warehouseContext.KeptWarehouseIds.Contains(w.Id));

        List<ScopeItem> items = await warehouses
            .OrderBy(w => w.Code).ThenBy(w => w.Id)
            .Select(w => new ScopeItem(
                w.Id, w.Code, w.NameAr, w.IsActive,
                warehouseContext.CanOperateAllWarehouses || warehouseContext.KeptWarehouseIds.Contains(w.Id)))
            .ToListAsync(ct);

        return Result.Success(new MyWarehouseScope(
            warehouseContext.HasAllWarehouses, warehouseContext.CanOperateAllWarehouses, items));
    }
}
