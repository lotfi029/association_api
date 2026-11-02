using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Kitchen.Contracts.Kitchens;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Kitchens;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Kitchens;

internal sealed class AssignKitchenStaffValidator : AbstractValidator<AssignKitchenStaffCommand>
{
    public AssignKitchenStaffValidator()
    {
        RuleFor(c => c.KitchenId).NotEmpty();
        RuleFor(c => c.EmployeeId).NotEmpty();
    }
}

/// <summary>
/// Kitchen.Kitchens.AssignStaff (D-KIT-3's own IsDangerous permission - it grants kitchen
/// visibility, mirroring Inventory.Warehouses.AssignKeeper). Org-wide administration, never
/// kitchen-scoped to the caller's own staffed kitchens - the first staff member of a brand-new
/// kitchen cannot be assigned by an existing staff member of it, since none exists yet.
/// <see cref="EmployeeId"/> is a bare Guid, no existence check against Hr (FR-INT-INV-001's own
/// rule mirrored here - this module cannot verify the id is a real employee without a cross-module
/// read it does not have).
/// </summary>
#pragma warning disable AMS0002 // Org-wide by design (see the class doc comment above) - this
// command's EmployeeId is the target employee being GIVEN kitchen scope, not the acting caller's
// own scope being narrowed; EnsureKitchenInScopeAsync/EnsureKitchenWritableAsync would incorrectly
// restrict who can assign a kitchen's very first staff member. Mirrors
// AssignWarehouseKeeperHandler's own identical pragma exactly.
internal sealed class AssignKitchenStaffHandler(KitchenDbContext db, TimeProvider timeProvider)
    : ICommandHandler<AssignKitchenStaffCommand>
{
    public async Task<Result> HandleAsync(AssignKitchenStaffCommand command, CancellationToken ct = default)
    {
        bool kitchenExists = await db.Kitchens.AnyAsync(k => k.Id == command.KitchenId, ct);
        if (!kitchenExists)
        {
            return Result.Failure(KitchenErrors.NotFound);
        }

        bool alreadyAssigned = await db.KitchenStaff
            .AnyAsync(s => s.KitchenId == command.KitchenId && s.EmployeeId == command.EmployeeId, ct);
        if (alreadyAssigned)
        {
            return Result.Failure(KitchenErrors.StaffAlreadyAssigned);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<KitchenStaff> staffResult = KitchenStaff.Create(command.KitchenId, command.EmployeeId, today).AddTo(db.KitchenStaff);
        if (staffResult.IsFailure)
        {
            return staffResult.Error;
        }

        KitchenStaff staff = staffResult.Value!;

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
#pragma warning restore AMS0002
