using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts.Warehouses;
using Inventory.Domain.Errors;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

internal sealed class AssignWarehouseKeeperValidator : AbstractValidator<AssignWarehouseKeeperCommand>
{
    public AssignWarehouseKeeperValidator()
    {
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.EmployeeId).NotEmpty();
    }
}

/// <summary>
/// Inventory.Warehouses.AssignKeeper (N2's own IsDangerous permission - it grants warehouse
/// visibility). Org-wide administration, never warehouse-scoped to the caller's own kept
/// warehouses - the first keeper of a brand-new warehouse cannot be assigned by an existing
/// keeper of it, since none exists yet. <see cref="EmployeeId"/> is a bare Guid, no navigation or
/// existence check against Hr (FR-INT-INV-001; this module cannot verify the id is a real
/// employee without a cross-module read it does not have).
/// </summary>
#pragma warning disable AMS0002 // Org-wide by design (see the class doc comment above) - this
// command's EmployeeId is the target employee being GIVEN warehouse scope, not the acting
// caller's own scope being narrowed; Hr's ApplyScope/EnsureInScopeAsync gate names have no
// meaning here, and EnsureWarehouseInScopeAsync would incorrectly restrict who can assign a
// warehouse's very first keeper. Recorded per CLAUDE.md's non-handler/handler suppression
// tripwire.
internal sealed class AssignWarehouseKeeperHandler(InventoryDbContext db, TimeProvider timeProvider, Hr.Contracts.IEmployeeDirectory employees)
    : ICommandHandler<AssignWarehouseKeeperCommand>
{
    public async Task<Result> HandleAsync(AssignWarehouseKeeperCommand command, CancellationToken ct = default)
    {
        bool warehouseExists = await db.Warehouses.AnyAsync(w => w.Id == command.WarehouseId, ct);
        if (!warehouseExists)
        {
            return Result.Failure(WarehouseErrors.NotFound);
        }

        // RVF: an active employee only (a keeper id nobody can be).
        if ((await employees.GetAsync([command.EmployeeId], ct)).FirstOrDefault() is not { IsActive: true })
        {
            return Result.Failure(WarehouseErrors.KeeperEmployeeNotFound);
        }

        bool alreadyAssigned = await db.WarehouseKeepers
            .AnyAsync(k => k.WarehouseId == command.WarehouseId && k.EmployeeId == command.EmployeeId, ct);
        if (alreadyAssigned)
        {
            return Result.Failure(WarehouseErrors.KeeperAlreadyAssigned);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<WarehouseKeeper> keeperResult = WarehouseKeeper.Create(command.WarehouseId, command.EmployeeId, today).AddTo(db.WarehouseKeepers);
        if (keeperResult.IsFailure)
        {
            return keeperResult.Error;
        }

        WarehouseKeeper keeper = keeperResult.Value!;

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
#pragma warning restore AMS0002
