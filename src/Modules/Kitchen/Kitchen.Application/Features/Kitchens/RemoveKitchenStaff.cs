using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Kitchens;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Kitchens;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Kitchens;

internal sealed class RemoveKitchenStaffValidator : AbstractValidator<RemoveKitchenStaffCommand>
{
    public RemoveKitchenStaffValidator()
    {
        RuleFor(c => c.KitchenId).NotEmpty();
        RuleFor(c => c.EmployeeId).NotEmpty();
    }
}

/// <summary>Kitchen.Kitchens.AssignStaff. Same org-wide, never-self-scoped reasoning as
/// <see cref="AssignKitchenStaffHandler"/> - mirrors RemoveWarehouseKeeperHandler's own identical
/// pragma exactly.</summary>
#pragma warning disable AMS0002 // Org-wide by design - see AssignKitchenStaffHandler's own pragma
// comment; the identical reasoning applies to removal.
internal sealed class RemoveKitchenStaffHandler(KitchenDbContext db) : ICommandHandler<RemoveKitchenStaffCommand>
{
    public async Task<Result> HandleAsync(RemoveKitchenStaffCommand command, CancellationToken ct = default)
    {
        KitchenStaff? staff = await db.KitchenStaff
            .FirstOrDefaultAsync(s => s.KitchenId == command.KitchenId && s.EmployeeId == command.EmployeeId, ct);
        if (staff is null)
        {
            return Result.Failure(KitchenErrors.StaffNotAssigned);
        }

        db.KitchenStaff.Remove(staff);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
#pragma warning restore AMS0002
