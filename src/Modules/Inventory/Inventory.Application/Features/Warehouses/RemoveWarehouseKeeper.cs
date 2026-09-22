using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Warehouses;
using Inventory.Domain.Errors;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

internal sealed class RemoveWarehouseKeeperValidator : AbstractValidator<RemoveWarehouseKeeperCommand>
{
    public RemoveWarehouseKeeperValidator()
    {
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.EmployeeId).NotEmpty();
    }
}

/// <summary>Inventory.Warehouses.AssignKeeper. Same org-wide, never-self-scoped reasoning as
/// <see cref="AssignWarehouseKeeperHandler"/> - removing the caller's own keeper assignment (e.g.
/// an admin who also keeps a warehouse, tidying up their own test assignment) must not be
/// rejected by a scope check that assumes the caller already keeps the warehouse in
/// question.</summary>
#pragma warning disable AMS0002 // Org-wide by design - see AssignWarehouseKeeperHandler's own
// pragma comment; the identical reasoning applies to removal.
internal sealed class RemoveWarehouseKeeperHandler(InventoryDbContext db) : ICommandHandler<RemoveWarehouseKeeperCommand>
{
    public async Task<Result> HandleAsync(RemoveWarehouseKeeperCommand command, CancellationToken ct = default)
    {
        WarehouseKeeper? keeper = await db.WarehouseKeepers
            .FirstOrDefaultAsync(k => k.WarehouseId == command.WarehouseId && k.EmployeeId == command.EmployeeId, ct);
        if (keeper is null)
        {
            return Result.Failure(WarehouseErrors.KeeperNotAssigned);
        }

        db.WarehouseKeepers.Remove(keeper);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
#pragma warning restore AMS0002
