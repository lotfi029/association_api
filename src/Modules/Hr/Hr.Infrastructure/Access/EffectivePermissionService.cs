using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Persistence;
using Hr.Domain.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Access;

internal interface IEffectivePermissionService
{
    Task<Hr.Domain.Access.PermissionSet> GetEffectivePermissionsAsync(Guid employeeId, CancellationToken ct);

    /// <summary>RV1 (HR-H2): another employee's effective permission names, for the G6 "can't manage a
    /// more-privileged account" check. The caller must already have scope-checked
    /// <paramref name="employeeId"/>. Works for an employee who never had access (null stamp).</summary>
    Task<IReadOnlySet<string>> GetPermissionNamesAsync(Guid employeeId, CancellationToken ct);

    /// <summary>The same names for several employees (a page of the list), in the same three reads. Every id asked for is in the
    /// answer; someone who holds nothing has an empty set.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlySet<string>>> GetPermissionNamesAsync(Guid[] employeeIds, CancellationToken ct);

    /// <summary>What the role changes for the employee (<see cref="PermissionEvaluator.EffectOfRole"/>), whether they hold it
    /// or not. The caller must already have scope-checked <paramref name="employeeId"/>.</summary>
    Task<IReadOnlySet<string>> GetRoleEffectAsync(Guid employeeId, Guid roleId, CancellationToken ct);
}

/// <summary>
/// The read path ACCESS-MANAGEMENT §6.2 describes, wired to this module's own
/// <see cref="PermissionEvaluator"/> (ported unchanged in H1, including <c>ExpandDenials</c> -
/// CLAUDE.md's note that the evaluator code, not §6.3, is the spec). Three queries (memberships, the
/// roles' permissions, overrides) and one pure call.
/// <para>
/// Built now (H3) because <see cref="Authentication.JwtProvider"/> needs it for the token's
/// <c>permissions</c> claims - the full read/write <c>Permissions/</c> feature surface (9
/// features: grant/deny overrides, role-claim management) is H5's job, built ON this same
/// service rather than a second implementation.
/// </para>
/// <para>
/// <b>AMS0002-exempt (FIX-5):</b> every call site resolves <c>employeeId</c> from the
/// already-authenticated principal issuing or refreshing their own token - never an arbitrary id
/// a caller supplies about someone else (see <see cref="Authentication.JwtProvider"/>'s own call).
/// A scope check against a value that can only ever be the caller's own id would always trivially
/// pass, the same reasoning as <c>ChangePasswordHandler</c>/<c>RevokeTokenHandler</c>'s existing
/// suppressions. Authentication infrastructure, not a manager-facing read.
/// </para>
/// </summary>
internal sealed class EffectivePermissionService(HrDbContext db, IPermissionRegistry registry, TimeProvider timeProvider)
    : IEffectivePermissionService
{
#pragma warning disable AMS0002
    public async Task<Hr.Domain.Access.PermissionSet> GetEffectivePermissionsAsync(Guid employeeId, CancellationToken ct)
    {
        string stamp = await db.Users
            .Where(u => u.Id == employeeId)
            .Select(u => u.SecurityStamp)
            .FirstAsync(ct) ?? string.Empty;

        return await EvaluateAsync(employeeId, stamp, ct);
    }
#pragma warning restore AMS0002

    // RV1 (HR-H2): reads no watched set (role memberships, role claims, overrides - never
    // DbSet<Employee>), so it needs no AMS0002 pragma. The placeholder stamp only satisfies
    // PermissionSet's constructor; nothing reads it.
    public async Task<IReadOnlySet<string>> GetPermissionNamesAsync(Guid employeeId, CancellationToken ct) =>
        (await GetPermissionNamesAsync([employeeId], ct))[employeeId];

    public async Task<IReadOnlyDictionary<Guid, IReadOnlySet<string>>> GetPermissionNamesAsync(Guid[] employeeIds, CancellationToken ct)
    {
        ILookup<Guid, string> roleGrants = await RoleGrantsAsync(employeeIds, exceptRoleId: null, ct);
        ILookup<Guid, (string Permission, bool IsGranted, DateTimeOffset? ExpiresAt)> overrides = await LiveOverridesAsync(employeeIds, ct);
        return employeeIds.ToDictionary(id => id, id => Evaluate(id, roleGrants, overrides, "rv1-target").Permissions);
    }

    private async Task<Hr.Domain.Access.PermissionSet> EvaluateAsync(Guid employeeId, string stamp, CancellationToken ct) =>
        Evaluate(
            employeeId, await RoleGrantsAsync([employeeId], exceptRoleId: null, ct), await LiveOverridesAsync([employeeId], ct), stamp);

    // DR: authentication infrastructure with no request error path - a refusal stays an exception, as before.
    private Hr.Domain.Access.PermissionSet Evaluate(
        Guid employeeId,
        ILookup<Guid, string> roleGrants,
        ILookup<Guid, (string Permission, bool IsGranted, DateTimeOffset? ExpiresAt)> overrides,
        string stamp) =>
        PermissionEvaluator.Evaluate(employeeId, [.. roleGrants[employeeId]], [.. overrides[employeeId]], registry, stamp).ValueOrThrow();

    // Reads no watched set either (see GetPermissionNamesAsync).
    public async Task<IReadOnlySet<string>> GetRoleEffectAsync(Guid employeeId, Guid roleId, CancellationToken ct)
    {
        ILookup<Guid, string> otherGrants = await RoleGrantsAsync([employeeId], exceptRoleId: roleId, ct);
        List<string> roleGrants = await db.RoleClaims
            .Where(rc => rc.RoleId == roleId && rc.ClaimType == PermissionClaim.Type)
            .Select(rc => rc.ClaimValue!)
            .ToListAsync(ct);

        ILookup<Guid, (string Permission, bool IsGranted, DateTimeOffset? ExpiresAt)> overrides = await LiveOverridesAsync([employeeId], ct);
        return PermissionEvaluator.EffectOfRole([.. otherGrants[employeeId]], roleGrants, [.. overrides[employeeId]], registry);
    }

    /// <summary>What each employee's roles give, without <paramref name="exceptRoleId"/> when there is one. The memberships and
    /// the roles' permissions are read apart, so a role held by a whole page of people comes back once.</summary>
    private async Task<ILookup<Guid, string>> RoleGrantsAsync(Guid[] employeeIds, Guid? exceptRoleId, CancellationToken ct)
    {
        var memberships = await db.UserRoles
            .Where(ur => employeeIds.Contains(ur.UserId) && (exceptRoleId == null || ur.RoleId != exceptRoleId))
            .Select(ur => new { ur.UserId, ur.RoleId })
            .ToListAsync(ct);

        Guid[] roleIds = [.. memberships.Select(m => m.RoleId).Distinct()];
        var claims = await db.RoleClaims
            .Where(rc => roleIds.Contains(rc.RoleId) && rc.ClaimType == PermissionClaim.Type)
            .Select(rc => new { rc.RoleId, rc.ClaimValue })
            .ToListAsync(ct);

        ILookup<Guid, string> permissionsOfRole = claims.ToLookup(c => c.RoleId, c => c.ClaimValue!);
        return memberships
            .SelectMany(m => permissionsOfRole[m.RoleId], (m, permission) => (m.UserId, Permission: permission))
            .Distinct()
            .ToLookup(g => g.UserId, g => g.Permission);
    }

    private async Task<ILookup<Guid, (string Permission, bool IsGranted, DateTimeOffset? ExpiresAt)>> LiveOverridesAsync(
        Guid[] employeeIds, CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        var overrideRows = await db.UserPermissionOverrides
            .Where(o => employeeIds.Contains(o.UserId) && (o.ExpiresAt == null || o.ExpiresAt > now))
            .Select(o => new { o.UserId, o.Permission, o.IsGranted, o.ExpiresAt })
            .ToListAsync(ct);
        return overrideRows.ToLookup(o => o.UserId, o => (o.Permission, o.IsGranted, o.ExpiresAt));
    }
}
