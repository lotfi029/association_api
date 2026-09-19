using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Roles;

internal sealed class RemoveRoleValidator : AbstractValidator<RemoveRoleCommand>
{
    public RemoveRoleValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.RoleId).NotEmpty();
    }
}

/// <summary>HR.Employees.AssignRoles. G5: an actor cannot modify their own roles. G1/G8: if this
/// role is what grants <c>Identity.Roles.AssignPermissions</c> to this employee, removing the
/// membership must not leave zero enabled holders.</summary>
internal sealed class RemoveRoleHandler(UserManager<Employee> userManager, RoleManager<AppRole> roleManager, HrDbContext db, ICurrentUser currentUser)
    : ICommandHandler<RemoveRoleCommand>
{
    public async Task<Result> HandleAsync(RemoveRoleCommand command, CancellationToken ct = default)
    {
        if (string.Equals(currentUser.UserId, command.EmployeeId.ToString(), StringComparison.Ordinal))
        {
            return Result.Failure(RoleErrors.CannotModifyOwnRoles);
        }

        Employee? employee = await userManager.FindByIdAsync(command.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure(EmployeeErrors.NotFound);
        }

        AppRole? role = await roleManager.FindByIdAsync(command.RoleId.ToString());
        if (role is null)
        {
            return Result.Failure(RoleErrors.NotFound);
        }

        if (!await userManager.IsInRoleAsync(employee, role.Name!))
        {
            return Result.Failure(RoleErrors.NotMember);
        }

        bool roleGrantsIt = await db.RoleClaims.AnyAsync(
            rc => rc.RoleId == command.RoleId && rc.ClaimType == PermissionClaim.Type
                  && rc.ClaimValue == IdentityPermissions.Roles.AssignPermissions, ct);
        if (roleGrantsIt)
        {
            bool stillHeld = await RoleAccessRails.WouldRemainHeldAfterMembershipRemovalAsync(
                db, IdentityPermissions.Roles.AssignPermissions, command.EmployeeId, command.RoleId, ct);
            if (!stillHeld)
            {
                return Result.Failure(RoleErrors.LastAssignPermissionsHolder);
            }
        }

        IdentityResult removeResult = await userManager.RemoveFromRoleAsync(employee, role.Name!);
        if (!removeResult.Succeeded)
        {
            string description = string.Join("; ", removeResult.Errors.Select(e => e.Description));
            return Result.Failure(Error.BadRequest("Role.RemoveFailed", description));
        }

        return Result.Success();
    }
}
