using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Warehouses;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

internal sealed class GetWarehouseKeepersValidator : AbstractValidator<GetWarehouseKeepersQuery>
{
    public GetWarehouseKeepersValidator() => RuleFor(q => q.WarehouseId).NotEmpty();
}

/// <summary>Inventory.Warehouses.AssignKeeper - the assign-keeper screen's own read, gated
/// identically to the write side (matches the picker-gating precedent already used throughout
/// this port).</summary>
internal sealed class GetWarehouseKeepersHandler(InventoryDbContext db)
    : IQueryHandler<GetWarehouseKeepersQuery, IReadOnlyList<WarehouseKeeperItem>>
{
    public async Task<Result<IReadOnlyList<WarehouseKeeperItem>>> HandleAsync(GetWarehouseKeepersQuery query, CancellationToken ct = default)
    {
        List<WarehouseKeeperItem> keepers = await db.WarehouseKeepers
            .Where(k => k.WarehouseId == query.WarehouseId)
            .OrderBy(k => k.AssignedOn).ThenBy(k => k.EmployeeId)
            .Select(k => new WarehouseKeeperItem(k.EmployeeId, k.AssignedOn))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<WarehouseKeeperItem>>(keepers);
    }
}
