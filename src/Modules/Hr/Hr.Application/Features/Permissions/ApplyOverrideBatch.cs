using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Application.Features.Employees;
using Hr.Contracts;
using Hr.Contracts.Permissions;
using Hr.Domain.Access;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Permissions;

internal sealed class ApplyOverrideBatchValidator : AbstractValidator<ApplyOverrideBatchCommand>
{
    public ApplyOverrideBatchValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty();
        RuleFor(c => c.Items).NotEmpty();
        RuleForEach(c => c.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.Permission).NotEmpty();
            item.RuleFor(i => i.State).Must(s => s is "Granted" or "Denied" or "Reset");
        });
    }
}

/// <summary>
/// HR.Employees.AssignPermissions. One screenful of changes, one transaction, one reason
/// (<see cref="ApplyOverrideBatchCommand"/>'s own doc comment - FR-ROL-008). G5/G6/G1/G8 apply the
/// same way single-change <see cref="GrantOverrideHandler"/>/<see cref="DenyOverrideHandler"/>/
/// <see cref="ResetOverrideHandler"/> do, but G6 is checked over the WHOLE batch before any write
/// - a batch is rejected as a unit, matching the source exactly - and the G1/G8 last-holder check
/// runs once, only if the batch actually removes this employee's hold on
/// <c>Identity.Roles.AssignPermissions</c> (a "Denied" item, or a "Reset" of an existing permanent
/// grant - the same two cases <see cref="DenyOverrideHandler"/>/<see cref="ResetOverrideHandler"/>
/// check individually). SEC-2/B1: now scope-checked via <c>ScopeGuard</c> - the G5 check above
/// makes the self-in-scope case (R1) moot here. Then <c>PrivilegeGuard</c>: never on a
/// more-privileged person, and never lifting a denial that takes away more than the actor holds; nothing of the batch is saved.
/// </summary>
internal sealed class ApplyOverrideBatchHandler(
    HrDbContext db, IPermissionRegistry registry, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider,
    UserManager<Employee> userManager, IEffectivePermissionService permissions)
    : ICommandHandler<ApplyOverrideBatchCommand>
{
    public async Task<Result> HandleAsync(ApplyOverrideBatchCommand command, CancellationToken ct = default)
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

        foreach (OverrideBatchItem item in command.Items)
        {
            if (!registry.Exists(item.Permission))
            {
                return Result.Failure(PermissionErrors.UnknownPermission);
            }
        }

        bool actorCanAssignPermissions = currentUser.HasPermission(IdentityPermissions.Roles.AssignPermissions);
        if (!actorCanAssignPermissions)
        {
            string[] beyondActor = [.. command.Items
                .Where(i => i.State == "Granted" && !currentUser.HasPermission(i.Permission))
                .Select(i => i.Permission)];
            if (beyondActor.Length > 0)
            {
                return Result.Failure(PermissionErrors.CannotGrantPermissionYouLack);
            }
        }

        List<UserPermissionOverride> existingOverrides = await db.UserPermissionOverrides
            .Where(o => o.UserId == command.EmployeeId)
            .ToListAsync(ct);
        var existingByPermission = existingOverrides.ToDictionary(o => o.Permission, StringComparer.Ordinal);
        DateTimeOffset now = timeProvider.GetUtcNow();

        foreach (OverrideBatchItem item in command.Items)
        {
            Result mayLift = PrivilegeGuard.EnsureMayLiftDenial(
                currentUser, registry, existingByPermission.GetValueOrDefault(item.Permission), now,
                deniedAgain: item.State == "Denied", newExpiresAt: item.ExpiresAt);
            if (mayLift.IsFailure)
            {
                return mayLift;
            }
        }

        OverrideBatchItem? assignPermissionsItem = command.Items.FirstOrDefault(
            i => string.Equals(i.Permission, IdentityPermissions.Roles.AssignPermissions, StringComparison.Ordinal));
        // RV1 (HR-M2): a deny of anything whose denial expands to AssignPermissions (e.g.
        // Identity.Roles.View) removes it too - not only a deny of the exact string.
        bool removesPermanentAssignPermissionsGrant =
            PermissionEvaluator.DenialRemoves(
                command.Items.Where(i => i.State == "Denied").Select(i => i.Permission),
                IdentityPermissions.Roles.AssignPermissions,
                registry)
            || assignPermissionsItem is { State: "Reset" }
                && existingByPermission.TryGetValue(IdentityPermissions.Roles.AssignPermissions, out UserPermissionOverride? currentGrant)
                && currentGrant is { IsGranted: true, ExpiresAt: null };
        if (removesPermanentAssignPermissionsGrant)
        {
            bool stillHeld = await AccessRails.WouldRemainHeldWithoutEmployeeAsync(
                db, IdentityPermissions.Roles.AssignPermissions, registry, command.EmployeeId, timeProvider, ct);
            if (!stillHeld)
            {
                return Result.Failure(PermissionErrors.LastAssignPermissionsHolder);
            }
        }

        var actorId = Guid.Parse(currentUser.UserId!);

        // RV1 (HR-M3, N6): this batch removes rights when it denies anything, or resets a live grant.
        bool removesRights = command.Items.Any(i =>
            i.State == "Denied"
            || i.State == "Reset"
                && existingByPermission.TryGetValue(i.Permission, out UserPermissionOverride? live)
                && live.IsGranted
                && (live.ExpiresAt is null || live.ExpiresAt > now));

        foreach (OverrideBatchItem item in command.Items)
        {
            existingByPermission.TryGetValue(item.Permission, out UserPermissionOverride? existing);

            if (item.State == "Reset")
            {
                if (existing is not null)
                {
                    db.UserPermissionOverrides.Remove(existing);
                }

                continue;
            }

            bool isGranted = item.State == "Granted";
            if (existing is null)
            {
                Result<UserPermissionOverride> created = isGranted
                    ? UserPermissionOverride.Grant(command.EmployeeId, item.Permission, actorId, command.Reason, now, item.ExpiresAt)
                    : UserPermissionOverride.Deny(command.EmployeeId, item.Permission, actorId, command.Reason, now, item.ExpiresAt);
                if (created.IsFailure)
                {
                    return Result.Failure(created.Error);
                }

                db.UserPermissionOverrides.Add(created.Value!);
            }
            else
            {
                Result changed = existing.ChangeGrant(isGranted, command.Reason, actorId, item.ExpiresAt, now);
                if (changed.IsFailure)
                {
                    return changed;
                }
            }
        }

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
