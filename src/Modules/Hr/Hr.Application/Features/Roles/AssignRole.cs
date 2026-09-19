using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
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
/// <see cref="RemoveRoleHandler"/>.</summary>
internal sealed class AssignRoleHandler(UserManager<Employee> userManager, RoleManager<AppRole> roleManager, ICurrentUser currentUser)
    : ICommandHandler<AssignRoleCommand>
{
    public async Task<Result> HandleAsync(AssignRoleCommand command, CancellationToken ct = default)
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
