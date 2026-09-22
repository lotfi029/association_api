using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Permissions;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Permissions;

internal sealed class DenyOverrideValidator : AbstractValidator<DenyOverrideCommand>
{
    public DenyOverrideValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.Permission).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty();
    }
}

/// <summary>
/// HR.Employees.AssignPermissions. G5: an actor cannot deny their own override. Not G6 - denying
/// beyond your own permissions is not an escalation. G1/G8: denying
/// <c>Identity.Roles.AssignPermissions</c> for this employee must not leave zero other enabled
/// employees holding it (through a role, or a permanent override). SEC-2/B1: now scope-checked
/// via <c>ScopeGuard</c> - the G5 check above makes the self-in-scope case (R1) moot here.
/// </summary>
internal sealed class DenyOverrideHandler(
    HrDbContext db, IPermissionRegistry registry, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : ICommandHandler<DenyOverrideCommand>
{
    public async Task<Result> HandleAsync(DenyOverrideCommand command, CancellationToken ct = default)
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

        if (!registry.Exists(command.Permission))
        {
            return Result.Failure(PermissionErrors.UnknownPermission);
        }

        if (string.Equals(command.Permission, IdentityPermissions.Roles.AssignPermissions, StringComparison.Ordinal))
        {
            bool stillHeld = await AccessRails.WouldRemainHeldWithoutEmployeeAsync(
                db, IdentityPermissions.Roles.AssignPermissions, command.EmployeeId, timeProvider, ct);
            if (!stillHeld)
            {
                return Result.Failure(PermissionErrors.LastAssignPermissionsHolder);
            }
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        var actorId = Guid.Parse(currentUser.UserId!);

        UserPermissionOverride? existing = await db.UserPermissionOverrides
            .FirstOrDefaultAsync(o => o.UserId == command.EmployeeId && o.Permission == command.Permission, ct);

        Result result;
        if (existing is null)
        {
            Result<UserPermissionOverride> created = UserPermissionOverride.Deny(
                command.EmployeeId, command.Permission, actorId, command.Reason, now, command.ExpiresAt);
            if (created.IsFailure)
            {
                return Result.Failure(created.Error);
            }

            db.UserPermissionOverrides.Add(created.Value!);
            result = Result.Success();
        }
        else
        {
            result = existing.ChangeGrant(false, command.Reason, actorId, command.ExpiresAt, now);
        }

        if (result.IsFailure)
        {
            return result;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
