using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Application.Features.Employees;
using Hr.Contracts;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Application.Features.Roles;

internal sealed class AssignRoleValidator : AbstractValidator<AssignRoleCommand>
{
    public AssignRoleValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.RoleId).NotEmpty();
    }
}

/// <summary>HR.Employees.AssignRoles. G5: an actor cannot modify their own roles, even holding
/// this permission - self-service role changes are never allowed, symmetrically with
/// <see cref="RemoveRoleHandler"/>. SEC-2/B1: now scope-checked via <c>ScopeGuard</c> - the G5
/// check above makes the self-in-scope case (R1) moot here, since self is already rejected before
/// the scope check runs.</summary>
internal sealed class AssignRoleHandler(
    HrDbContext db, UserManager<Employee> userManager, RoleManager<AppRole> roleManager,
    ICurrentUser currentUser, IEmployeeContext employeeContext, IEffectivePermissionService permissions)
    : ICommandHandler<AssignRoleCommand>
{
    public async Task<Result> HandleAsync(AssignRoleCommand command, CancellationToken ct = default)
    {
        if (string.Equals(currentUser.UserId, command.EmployeeId.ToString(), StringComparison.Ordinal))
        {
            return Result.Failure(RoleErrors.CannotModifyOwnRoles);
        }

        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        Employee? employee = await userManager.FindByIdAsync(command.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure(EmployeeErrors.NotFound);
        }

        if (employee.SecurityStamp is null)
        {
            return Result.Failure(EmployeeErrors.AccessNotGranted);
        }

        AppRole? role = await roleManager.FindByIdAsync(command.RoleId.ToString());
        if (role is null)
        {
            return Result.Failure(RoleErrors.NotFound);
        }

        // RV1 (HR-H1, N8): G6 for role membership - the role must be within the actor's own
        // permissions (Admin and an added role need Identity.Roles.AssignPermissions outright), and so must the target.
        Result withinActor = await PrivilegeGuard.EnsureRoleWithinActorAsync(db, currentUser, role, ct);
        if (withinActor.IsSuccess)
        {
            withinActor = await PrivilegeGuard.EnsureTargetWithinActorAsync(permissions, currentUser, employee.Id, ct);
        }

        if (withinActor.IsFailure)
        {
            return withinActor;
        }

        if (await userManager.IsInRoleAsync(employee, role.Name!))
        {
            return Result.Failure(RoleErrors.AlreadyMember);
        }

        IdentityResult addResult = await userManager.AddToRoleAsync(employee, role.Name!);
        if (!addResult.Succeeded)
        {
            string description = string.Join("; ", addResult.Errors.Select(e => e.Description));
            return Result.Failure(Error.BadRequest("Role.AssignFailed", description));
        }

        return Result.Success();
    }
}
