using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Contracts;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

/// <summary>
/// RV1 (HR-H1/H2): the G6 rule ("can't hand out more than you hold") extended from role-permission
/// edits and override grants (H4/H5) to role membership and credentials. An actor holding
/// <c>Identity.Roles.AssignPermissions</c> passes every check, the same escape hatch G6 already has.
/// Every caller has already passed its own route permission and its scope check (404) - these run
/// after, as the state check (403).
/// </summary>
internal static class PrivilegeGuard
{
    /// <summary>Assigning or removing <paramref name="role"/>: the Admin system role needs
    /// <c>AssignPermissions</c> outright; any other role needs every one of its permissions to be
    /// held by the actor.</summary>
    public static async Task<Result> EnsureRoleWithinActorAsync(
        HrDbContext db, ICurrentUser currentUser, AppRole role, CancellationToken ct)
    {
        if (currentUser.HasPermission(IdentityPermissions.Roles.AssignPermissions))
        {
            return Result.Success();
        }

        if (role.IsSystemRole && string.Equals(role.Name, SystemRoleNames.Admin, StringComparison.Ordinal))
        {
            return Result.Failure(RoleErrors.CannotGrantBeyondOwnPermissions);
        }

        List<string> rolePermissions = await db.RoleClaims
            .Where(rc => rc.RoleId == role.Id && rc.ClaimType == PermissionClaim.Type)
            .Select(rc => rc.ClaimValue!)
            .ToListAsync(ct);

        return rolePermissions.TrueForAll(currentUser.HasPermission)
            ? Result.Success()
            : Result.Failure(RoleErrors.CannotGrantBeyondOwnPermissions);
    }

    /// <summary>Resetting the password of, granting access to, or changing the roles of
    /// <paramref name="employeeId"/>: the target's effective permissions must all be held by the
    /// actor (N8 - any more-privileged target, not only Admin).</summary>
    public static async Task<Result> EnsureTargetWithinActorAsync(
        IEffectivePermissionService permissions, ICurrentUser currentUser, Guid employeeId, CancellationToken ct)
    {
        if (currentUser.HasPermission(IdentityPermissions.Roles.AssignPermissions))
        {
            return Result.Success();
        }

        IReadOnlySet<string> held = await permissions.GetPermissionNamesAsync(employeeId, ct);
        return held.All(currentUser.HasPermission)
            ? Result.Success()
            : Result.Failure(EmployeeErrors.CannotManageMorePrivileged);
    }
}
