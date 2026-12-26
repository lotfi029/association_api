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
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Permissions;

internal sealed class GrantOverrideValidator : AbstractValidator<GrantOverrideCommand>
{
    public GrantOverrideValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.Permission).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty();
    }
}

/// <summary>
/// HR.Employees.AssignPermissions. G5: an actor cannot grant themselves an override, regardless
/// of what permission they hold. G6: without <c>Identity.Roles.AssignPermissions</c>, an actor
/// cannot grant a permission they do not themselves hold - denying is not gated the same way (the
/// source's own reasoning: denying beyond your own permissions is not an escalation, and is G1's
/// problem, not G6's, if it ever matters). G7 is enforced inside
/// <see cref="UserPermissionOverride.Grant"/>/<see cref="UserPermissionOverride.ChangeGrant"/>
/// (H1) - an override cannot be created already lapsed. SEC-2/B1: now scope-checked via
/// <c>ScopeGuard</c> - the G5 check above makes the self-in-scope case (R1) moot here.
/// Then <c>PrivilegeGuard</c>: never on a more-privileged person, and never over a denial that takes away more than the actor holds.
/// </summary>
internal sealed class GrantOverrideHandler(
    HrDbContext db, IPermissionRegistry registry, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider,
    IEffectivePermissionService permissions)
    : ICommandHandler<GrantOverrideCommand>
{
    public async Task<Result> HandleAsync(GrantOverrideCommand command, CancellationToken ct = default)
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

        if (!registry.Exists(command.Permission))
        {
            return Result.Failure(PermissionErrors.UnknownPermission);
        }

        if (!currentUser.HasPermission(IdentityPermissions.Roles.AssignPermissions)
            && !currentUser.HasPermission(command.Permission))
        {
            return Result.Failure(PermissionErrors.CannotGrantPermissionYouLack);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        var actorId = Guid.Parse(currentUser.UserId!);

        UserPermissionOverride? existing = await db.UserPermissionOverrides
            .FirstOrDefaultAsync(o => o.UserId == command.EmployeeId && o.Permission == command.Permission, ct);

        Result mayLift = PrivilegeGuard.EnsureMayLiftDenial(currentUser, registry, existing, now);
        if (mayLift.IsFailure)
        {
            return mayLift;
        }

        Result result;
        if (existing is null)
        {
            Result<UserPermissionOverride> created = UserPermissionOverride.Grant(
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
            result = existing.ChangeGrant(true, command.Reason, actorId, command.ExpiresAt, now);
        }

        if (result.IsFailure)
        {
            return result;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
