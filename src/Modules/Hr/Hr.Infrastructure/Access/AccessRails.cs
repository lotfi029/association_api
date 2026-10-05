using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Domain.Access;
using Hr.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Access;

/// <summary>
/// G1/G8's shared primitive - "does at least one enabled employee still hold a given permission
/// after this change". Association's own <c>AccessRails.cs</c> (the name kept, not
/// <c>RoleAccessRails</c> as H4 first called it - H5 added a permission-override-side check to
/// the same file, matching the source's own single shared helper rather than one per feature).
/// Deliberately not inline in a handler, for two reasons at once: several call sites need the
/// identical logic (<c>SetRolePermissionsHandler</c>/<c>RemoveRoleHandler</c> from H4,
/// <c>DenyOverrideHandler</c>/<c>ApplyOverrideBatchHandler</c> from H5), and this is an org-wide
/// security invariant check, not a manager-facing employee list. It must NOT be narrowed by
/// <c>ApplyScope</c> (H8) the way <c>HR.Employees.*</c> list queries are - a manager losing a role
/// must not be judged only against their own department's holders.
/// <para>
/// <b>FIX-5 correction: this IS an AMS0002 suppression, and the claim above that it wasn't was
/// already wrong before FIX-5, not only after it.</b> The pre-FIX-5 reasoning ("AMS0002 only
/// inspects a handler's `HandleAsync` itself, never call targets it invokes") mischaracterised
/// the analyzer even at the time: condition (a) walks to the nearest enclosing
/// <c>MethodDeclarationSyntax</c> - ANY method on the containing class, not only
/// <c>HandleAsync</c> - and it was gated on the containing class being a CQRS handler, not on
/// being inside `HandleAsync` specifically. <c>AccessRails</c> was invisible only because it is a
/// plain static class, never a handler - a fact FIX-5 removes as an escape. What stays correct on
/// the merits, and is the actual reason this suppression is right: an org-wide "does anyone still
/// hold this permission" query must never be narrowed by <c>ApplyScope</c>. Suppressed here - see
/// CLAUDE.md's non-handler-helper suppression list (FIX-5).
/// </para>
/// <para>
/// <b>Correction, post-FIX-9 review:</b> the suppression is per-method, not class-wide. FIX-5's
/// first cut wrapped the whole class declaration, which silently exempted every future method
/// added to this type too, including one that might not deserve the exemption - the exact "quiet
/// zone" shape FIX-5 itself exists to close, recreated one level down. Each of the five methods
/// below carries its own pragma pair instead, so a sixth method added later starts unsuppressed
/// and has to earn its own exemption, the same as everywhere else in the module.
/// </para>
/// </summary>
internal static class AccessRails
{
    /// <summary>G1/G8, checked from <c>SetRolePermissionsHandler</c>: would <paramref
    /// name="permission"/> still be held by at least one enabled employee if <paramref
    /// name="roleId"/>'s permission set became <paramref name="proposedPermissions"/>?</summary>
#pragma warning disable AMS0002
    public static async Task<bool> WouldRemainHeldAfterRoleChangeAsync(
        HrDbContext db,
        string permission,
        IPermissionRegistry registry,
        Guid roleId,
        IReadOnlyCollection<string> proposedPermissions,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        HashSet<Guid> holders = await HoldersThroughOtherRolesAsync(db, permission, roleId, ct);

        if (proposedPermissions.Contains(permission))
        {
            List<Guid> ownMembers = await (
                from ur in db.UserRoles
                join u in db.Users on ur.UserId equals u.Id
                where ur.RoleId == roleId && u.HasSystemAccess && u.EmploymentStatus == EmploymentStatus.Active
                select u.Id).ToListAsync(ct);
            holders.UnionWith(ownMembers);
        }

        await AddPermanentOverrideHoldersAndRemoveDeniedAsync(db, permission, registry, holders, timeProvider, ct);
        return holders.Count > 0;
    }
#pragma warning restore AMS0002

    /// <summary>G1/G8, checked from <c>RemoveRoleHandler</c>: would <paramref name="permission"/>
    /// still be held by at least one enabled employee if <paramref name="employeeId"/>'s
    /// membership in <paramref name="roleId"/> were removed?</summary>
#pragma warning disable AMS0002
    public static async Task<bool> WouldRemainHeldAfterMembershipRemovalAsync(
        HrDbContext db, string permission, IPermissionRegistry registry, Guid employeeId, Guid roleId, TimeProvider timeProvider, CancellationToken ct)
    {
        HashSet<Guid> holders = await HoldersThroughOtherRolesAsync(db, permission, roleId, ct, excludeEmployeeId: employeeId);

        List<Guid> ownMembers = await (
            from ur in db.UserRoles
            join u in db.Users on ur.UserId equals u.Id
            where ur.RoleId == roleId && u.HasSystemAccess && u.EmploymentStatus == EmploymentStatus.Active
                  && ur.UserId != employeeId
            select u.Id).ToListAsync(ct);
        holders.UnionWith(ownMembers);

        await AddPermanentOverrideHoldersAndRemoveDeniedAsync(db, permission, registry, holders, timeProvider, ct);
        return holders.Count > 0;
    }
#pragma warning restore AMS0002

    /// <summary>G1/G8, checked from <c>DenyOverrideHandler</c>/<c>ApplyOverrideBatchHandler</c>
    /// when the change touches <c>Identity.Roles.AssignPermissions</c> for
    /// <paramref name="excludedEmployeeId"/>: would it still be held by at least one OTHER
    /// enabled employee - through a role claim, or a permanent override - if
    /// <paramref name="excludedEmployeeId"/>'s own hold on it were removed?</summary>
#pragma warning disable AMS0002
    public static async Task<bool> WouldRemainHeldWithoutEmployeeAsync(
        HrDbContext db, string permission, IPermissionRegistry registry, Guid excludedEmployeeId, TimeProvider timeProvider, CancellationToken ct)
    {
        List<Guid> roleHolderIds = await (
            from ur in db.UserRoles
            join rc in db.RoleClaims on ur.RoleId equals rc.RoleId
            join u in db.Users on ur.UserId equals u.Id
            where rc.ClaimType == PermissionClaim.Type && rc.ClaimValue == permission
                  && u.HasSystemAccess && u.EmploymentStatus == EmploymentStatus.Active
            select u.Id).ToListAsync(ct);

        var holders = new HashSet<Guid>(roleHolderIds);
        await AddPermanentOverrideHoldersAndRemoveDeniedAsync(db, permission, registry, holders, timeProvider, ct);
        holders.Remove(excludedEmployeeId);
        return holders.Count > 0;
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002
    private static async Task<HashSet<Guid>> HoldersThroughOtherRolesAsync(
        HrDbContext db, string permission, Guid excludedRoleId, CancellationToken ct, Guid? excludeEmployeeId = null)
    {
        List<Guid> holderIds = await (
            from ur in db.UserRoles
            join rc in db.RoleClaims on ur.RoleId equals rc.RoleId
            join u in db.Users on ur.UserId equals u.Id
            where ur.RoleId != excludedRoleId && rc.ClaimType == PermissionClaim.Type && rc.ClaimValue == permission
                  && u.HasSystemAccess && u.EmploymentStatus == EmploymentStatus.Active
            select u.Id).ToListAsync(ct);

        var holders = new HashSet<Guid>(holderIds);
        if (excludeEmployeeId is { } exclude)
        {
            holders.Remove(exclude);
        }

        return holders;
    }
#pragma warning restore AMS0002

    /// <summary>Folds in permanent (non-expiring) override grants and subtracts live denies - a
    /// deny always wins, a temporary grant never counts toward "still held" (G8).</summary>
#pragma warning disable AMS0002
    private static async Task AddPermanentOverrideHoldersAndRemoveDeniedAsync(
        HrDbContext db, string permission, IPermissionRegistry registry, HashSet<Guid> holders, TimeProvider timeProvider, CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();

        List<Guid> permanentOverrideHolderIds = await (
            from o in db.UserPermissionOverrides
            join u in db.Users on o.UserId equals u.Id
            where o.Permission == permission && o.IsGranted && o.ExpiresAt == null
                  && u.HasSystemAccess && u.EmploymentStatus == EmploymentStatus.Active
            select u.Id).ToListAsync(ct);
        holders.UnionWith(permanentOverrideHolderIds);

        // RV1 (HR-M2): a live deny of anything whose denial expands to `permission` removes it too
        // (PermissionEvaluator.ExpandDenials) - not only a deny of the exact string.
        List<string> removing = [.. PermissionEvaluator.DenialsThatRemove(permission, registry)];
        List<Guid> deniedIds = await db.UserPermissionOverrides
            .Where(o => removing.Contains(o.Permission) && !o.IsGranted && (o.ExpiresAt == null || o.ExpiresAt > now))
            .Select(o => o.UserId)
            .ToListAsync(ct);
        holders.ExceptWith(deniedIds);
    }
#pragma warning restore AMS0002
}
