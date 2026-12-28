using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Application.Features.Employees;
using Hr.Contracts;
using Hr.Contracts.Permissions;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Permissions;

internal sealed class ResetOverrideValidator : AbstractValidator<ResetOverrideCommand>
{
    public ResetOverrideValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.Permission).NotEmpty();
    }
}

/// <summary>
/// HR.Employees.AssignPermissions. A real row delete, not a soft delete - one of two named BR-007
/// exceptions in this codebase (H4's role-claims replace-all is the other): an override is an
/// exception record, not the business fact BR-007 protects, and resetting it is fully recoverable
/// by granting again. Matches Association's own explicit exception list.
/// <para>
/// <b>G5</b>: an actor cannot reset their own override. <b>G1/G8, closed here rather than
/// reproduced as a gap</b>: the source does not guard <c>ResetAsync</c> against removing the last
/// permanent grant of <c>Identity.Roles.AssignPermissions</c> - only its deny path does. Resetting
/// a permanent grant has the identical effect (the permission stops being held through this
/// override), so this port checks it here too, deliberately diverging from the source to close a
/// real gap rather than port it - see PROGRESS.md's H5 entry.
/// </para>
/// <para>SEC-2/B1: now scope-checked via <c>ScopeGuard</c> - the G5 check above makes the
/// self-in-scope case (R1) moot here. Then <c>PrivilegeGuard</c>: never on a more-privileged person, and
/// never a denial that takes away more than the actor holds.</para>
/// </summary>
internal sealed class ResetOverrideHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider,
    IPermissionRegistry registry, UserManager<Employee> userManager, IEffectivePermissionService permissions)
    : ICommandHandler<ResetOverrideCommand>
{
    public async Task<Result> HandleAsync(ResetOverrideCommand command, CancellationToken ct = default)
    {
        if (string.Equals(currentUser.UserId, command.EmployeeId.ToString(), StringComparison.Ordinal))
        {
            return Result.Failure(PermissionErrors.CannotModifyOwnOverrides);
        }

        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        Result withinActor = await PrivilegeGuard.EnsureTargetWithinActorAsync(permissions, currentUser, command.EmployeeId, ct);
        if (withinActor.IsFailure)
        {
            return withinActor;
        }

        UserPermissionOverride? existing = await db.UserPermissionOverrides
            .FirstOrDefaultAsync(o => o.UserId == command.EmployeeId && o.Permission == command.Permission, ct);
        if (existing is null)
        {
            return Result.Failure(PermissionErrors.NoOverride);
        }

        Result mayLift = PrivilegeGuard.EnsureMayLiftDenial(currentUser, registry, existing, timeProvider.GetUtcNow());
        if (mayLift.IsFailure)
        {
            return mayLift;
        }

        if (existing.IsGranted
            && string.Equals(existing.Permission, IdentityPermissions.Roles.AssignPermissions, StringComparison.Ordinal)
            && existing.ExpiresAt is null)
        {
            bool stillHeld = await AccessRails.WouldRemainHeldWithoutEmployeeAsync(
                db, IdentityPermissions.Roles.AssignPermissions, registry, command.EmployeeId, timeProvider, ct);
            if (!stillHeld)
            {
                return Result.Failure(PermissionErrors.LastAssignPermissionsHolder);
            }
        }

        // RV1 (HR-M3, N6): resetting a live grant takes a right away - end the employee's live
        // tokens now. Resetting a deny only adds, so it never bumps.
        bool removesRights = existing.IsGranted
            && (existing.ExpiresAt is null || existing.ExpiresAt > timeProvider.GetUtcNow());
        db.UserPermissionOverrides.Remove(existing);
        if (removesRights)
        {
            Result bumped = await SecurityStampBump.BumpAsync(userManager, command.EmployeeId);
            if (bumped.IsFailure)
            {
                return bumped;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
