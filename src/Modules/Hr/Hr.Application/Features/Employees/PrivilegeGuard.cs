using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Contracts;
using Hr.Domain.Access;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

/// <summary>
/// RV1 (HR-H1/H2): the G6 rule ("can't hand out more than you hold") extended from role-permission
/// edits and override grants (H4/H5) to role membership and credentials, and then to the status,
/// sign-in, lock and permission overrides of a person. An actor holding
/// <c>Identity.Roles.AssignPermissions</c> passes every check, the same escape hatch G6 already has.
/// Every caller has already passed its own route permission and its scope check (404) - these run
/// after, as the state check (403).
/// </summary>
internal static class PrivilegeGuard
{
    /// <summary>Assigning or removing <paramref name="role"/>: a role the association added (not in
    /// <see cref="RoleCatalog"/>), whatever it holds, and the Admin system role need <c>AssignPermissions</c>
    /// outright; any other default role needs every one of its permissions to be held by the actor.</summary>
    public static async Task<Result> EnsureRoleWithinActorAsync(
        HrDbContext db, ICurrentUser currentUser, AppRole role, CancellationToken ct)
    {
        List<string> rolePermissions = await db.RoleClaims
            .Where(rc => rc.RoleId == role.Id && rc.ClaimType == PermissionClaim.Type)
            .Select(rc => rc.ClaimValue!)
            .ToListAsync(ct);

        return EnsureRoleWithinActor(currentUser, role, rolePermissions);
    }

    /// <summary>The same rule for a caller that already read the role's own permissions
    /// (<paramref name="rolePermissions"/>): the roles list answers it for every role.</summary>
    public static Result EnsureRoleWithinActor(ICurrentUser currentUser, AppRole role, IEnumerable<string> rolePermissions)
    {
        if (currentUser.HasPermission(IdentityPermissions.Roles.AssignPermissions))
        {
            return Result.Success();
        }

        if (RoleCatalog.Find(role.Name) is null)
        {
            return Result.Failure(RoleErrors.AddedRoleNeedsAssignPermissions);
        }

        if (role.IsSystemRole && string.Equals(role.Name, SystemRoleNames.Admin, StringComparison.Ordinal))
        {
            return Result.Failure(RoleErrors.CannotGrantBeyondOwnPermissions);
        }

        return rolePermissions.All(currentUser.HasPermission)
            ? Result.Success()
            : Result.Failure(RoleErrors.CannotGrantBeyondOwnPermissions);
    }

    /// <summary>Every command that acts on another person's account: password, access (granting,
    /// revoking, unlocking), employment status, roles and permission overrides. The effective
    /// permissions of <paramref name="employeeId"/> must all be held by the actor (N8 - any
    /// more-privileged target, not only Admin). They come from roles and overrides alone, so a
    /// suspended person or one without access is judged the same way. Reads are not guarded.</summary>
    public static async Task<Result> EnsureTargetWithinActorAsync(
        IEffectivePermissionService permissions, ICurrentUser currentUser, Guid employeeId, CancellationToken ct)
    {
        if (currentUser.HasPermission(IdentityPermissions.Roles.AssignPermissions))
        {
            return Result.Success();
        }

        IReadOnlySet<string> held = await permissions.GetPermissionNamesAsync(employeeId, ct);
        return IsWithinActor(currentUser, held)
            ? Result.Success()
            : Result.Failure(EmployeeErrors.CannotManageMorePrivileged);
    }

    /// <summary>The same rule for a page of people, read together: those of <paramref name="employeeIds"/> whom
    /// <see cref="EnsureTargetWithinActorAsync"/> lets the actor act on. The employees list answers <c>MayManage</c> with it.</summary>
    public static async Task<IReadOnlySet<Guid>> TargetsWithinActorAsync(
        IEffectivePermissionService permissions, ICurrentUser currentUser, Guid[] employeeIds, CancellationToken ct)
    {
        if (currentUser.HasPermission(IdentityPermissions.Roles.AssignPermissions))
        {
            return employeeIds.ToHashSet();
        }

        IReadOnlyDictionary<Guid, IReadOnlySet<string>> held = await permissions.GetPermissionNamesAsync(employeeIds, ct);
        return employeeIds.Where(id => IsWithinActor(currentUser, held[id])).ToHashSet();
    }

    private static bool IsWithinActor(ICurrentUser currentUser, IReadOnlySet<string> held) => held.All(currentUser.HasPermission);

    /// <summary>G6 on a denial: ending one hands the permission back, so the actor must hold everything it takes away.
    /// <see cref="EnsureTargetWithinActorAsync"/> can't see this - a denied permission is not among the target's effective ones.
    /// A denial is lifted by cancelling it, by granting over it, or by denying again with an earlier end. One that has already
    /// ended gives nothing back and is not guarded.</summary>
    /// <param name="existing">The override as it stands, before the change.</param>
    /// <param name="deniedAgain">The change keeps it a denial, until <paramref name="newExpiresAt"/> (null: for good).</param>
    public static Result EnsureMayLiftDenial(
        ICurrentUser currentUser, IPermissionRegistry registry, UserPermissionOverride? existing, DateTimeOffset now,
        bool deniedAgain = false, DateTimeOffset? newExpiresAt = null)
    {
        if (existing is null || existing.IsGranted || !existing.IsLive(now)
            || currentUser.HasPermission(IdentityPermissions.Roles.AssignPermissions))
        {
            return Result.Success();
        }

        bool endsNoSooner = newExpiresAt is null || existing.ExpiresAt is { } currentEnd && newExpiresAt >= currentEnd;
        if (deniedAgain && endsNoSooner)
        {
            return Result.Success();
        }

        return PermissionEvaluator.RemovedByDenialOf(existing.Permission, registry).All(currentUser.HasPermission)
            ? Result.Success()
            : Result.Failure(PermissionErrors.CannotLiftDenialYouLack);
    }
}
