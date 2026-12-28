using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class UnlockEmployeeValidator : AbstractValidator<UnlockEmployeeCommand>
{
    public UnlockEmployeeValidator() => RuleFor(c => c.EmployeeId).NotEmpty();
}

/// <summary>
/// HR.Employees.Unlock. FR-ACT-007: clears <c>LockoutEnd</c> directly - a plain property
/// assignment on the <c>IdentityUser&lt;Guid&gt;</c>-derived entity, matching the source's own
/// literal mechanism exactly (not a <c>UserManager.SetLockoutEndDateAsync</c> call). SEC-1/A1:
/// also resets <c>AccessFailedCount</c> via <c>UserManager.ResetAccessFailedCountAsync</c> - the
/// source leaves the counter untouched because lockout never actually worked there either
/// (<c>LockoutEnabled</c> was never set), so clearing only <c>LockoutEnd</c> was enough to make
/// the next sign-in succeed regardless. Now that lockout is real, leaving the counter at 5+ would
/// re-trip <c>IsLockedOutAsync</c>... on the FIRST subsequent failed attempt, one strike instead
/// of five - an unlock that does not actually restore five attempts. SEC-2/B1: now scope-checked
/// via <c>ScopeGuard</c>. No G5 self-check - unlocking oneself is not an escalation. Then
/// <c>PrivilegeGuard</c>: a locked more-privileged person waits the half hour or asks an administrator.
/// </summary>
internal sealed class UnlockEmployeeHandler(
    HrDbContext db, UserManager<Employee> userManager, ICurrentUser currentUser, IEmployeeContext employeeContext,
    IEffectivePermissionService permissions)
    : ICommandHandler<UnlockEmployeeCommand>
{
    public async Task<Result> HandleAsync(UnlockEmployeeCommand command, CancellationToken ct = default)
    {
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

        Result withinActor = await PrivilegeGuard.EnsureTargetWithinActorAsync(permissions, currentUser, command.EmployeeId, ct);
        if (withinActor.IsFailure)
        {
            return withinActor;
        }

        employee.LockoutEnd = null;
        await userManager.ResetAccessFailedCountAsync(employee);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
