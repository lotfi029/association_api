using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Warehouses;
using Inventory.Domain.Enums;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

internal sealed class GetMyWarehouseScopeValidator : AbstractValidator<GetMyWarehouseScopeQuery>
{
    public GetMyWarehouseScopeValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

/// <summary>B1: the caller's own warehouse scope, bare <c>RequireAuthorization</c>. With
/// <see cref="IWarehouseContext.HasAllWarehouses"/>, every active warehouse; otherwise the caller's
/// scoped ones, active OR inactive. KS-A1 (S2/S7): <c>kind</c> Main (default) | Kitchen | All, and the
/// scoped set now includes the kitchen stores the caller sees from the kitchen side; each row's
/// <c>CanOperate</c> follows the same rule the write guard enforces (for a kitchen store, the
/// <c>KitchenStoreManagedFrom</c> mode).</summary>
internal sealed class GetMyWarehouseScopeHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetMyWarehouseScopeQuery, MyWarehouseScope>
{
    public async Task<Result<MyWarehouseScope>> HandleAsync(GetMyWarehouseScopeQuery query, CancellationToken ct = default)
    {
        IQueryable<Warehouse> warehouses = warehouseContext.HasAllWarehouses
            ? db.Warehouses.Where(w => w.IsActive)
            : db.Warehouses.Where(w => warehouseContext.ScopedWarehouseIds.Contains(w.Id));

        warehouses = WarehouseKinds.Parse(query.Kind) switch
        {
            WarehouseKind.Main => warehouses.Where(w => w.KitchenId == null),
            WarehouseKind.Kitchen => warehouses.Where(w => w.KitchenId != null),
            _ => warehouses,
        };

        var rows = await warehouses
            .OrderBy(w => w.Code).ThenBy(w => w.Id)
            .Select(w => new { w.Id, w.Code, w.NameAr, w.IsActive, w.KitchenId })
            .ToListAsync(ct);

        KitchenStoreManagedFrom mode = await WarehouseScopeGuard.ManagedFromAsync(db, ct);
        List<ScopeItem> items =
        [
            .. rows.Select(w => new ScopeItem(
                w.Id, w.Code, w.NameAr, w.IsActive,
                WarehouseScopeGuard.CanOperate(warehouseContext, w.Id, w.KitchenId is not null, mode),
                w.KitchenId is not null)),
        ];

        return Result.Success(new MyWarehouseScope(
            warehouseContext.HasAllWarehouses, warehouseContext.CanOperateAllWarehouses, items));
    }
}
