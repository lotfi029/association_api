using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Contracts;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// Default permission claims per system role (FR-ROL-001). Ported from Association's own
/// `RoleClaimSeeder.cs` default-claims table, trimmed to what this module's registry actually
/// declares - Association's HR/Manager/Employee lists also reference Attendance, Dashboard,
/// Reports and Notification permissions, none of which exist here (out of scope since B1); those
/// entries are simply absent rather than substituted with something invented.
/// <para>
/// <b>Additive, never removes existing claims outright - but re-asserts every default on every
/// boot, including ones an admin has since revoked via <c>SetRolePermissionsCommand</c> (H4).</b>
/// Confirmed by hand in H6 (see PROGRESS.md): revoking a default HR-role permission (originally
/// <c>HR.LeaveTypes.Create</c>, removed by LEAVE-2 - the mechanism, not the example, is what
/// matters and is unchanged), restarting, and finding it restored. The seeder cannot tell "never
/// granted" from
/// "deliberately removed" - it only diffs the desired default set against what currently exists,
/// exactly matching Association's own seeder (its "never re-added" is true only in the narrow
/// sense that an EXISTING claim is never touched; a REMOVED one is indistinguishable from a
/// missing one and gets re-added the next time this runs). An admin who wants a default
/// permission permanently off a system role needs a durable per-employee override (H5), not a
/// role-level revocation of something this seeder still lists as a default - or this seeder's own
/// default table needs editing, the same way any other seeded default is changed.
/// </para>
/// </summary>
internal static class RoleClaimSeeder
{
    public static async Task SeedAsync(HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, CancellationToken ct)
    {
        await SeedRoleAsync(db, roleManager, registry.All.Select(p => p.Permission), SystemRoleNames.Admin, ct);
        await SeedRoleAsync(db, roleManager, registry.All.Where(p => p.Module == "HR").Select(p => p.Permission), SystemRoleNames.HR, ct);
        await SeedRoleAsync(db, roleManager, ManagerPermissions(), SystemRoleNames.Manager, ct);
        await SeedRoleAsync(db, roleManager, EmployeePermissions(), SystemRoleNames.Employee, ct);

        await db.SaveChangesAsync(ct);
    }

    /// <summary>4 permissions this repo's registry has that Association's Manager list also
    /// names, plus every Employee-role permission (Association's own
    /// <c>ManagerRolePermissions</c> spreads in <c>EmployeeRolePermissions()</c> verbatim, not a
    /// generic "every Employee-entity permission" rule).</summary>
    private static IEnumerable<string> ManagerPermissions() =>
    [
        HrPermissions.Employees.View,
        HrPermissions.Leaves.View,
        HrPermissions.Leaves.Approve,
        HrPermissions.Leaves.Reject,
        .. EmployeePermissions(),
    ];

    private static IEnumerable<string> EmployeePermissions() =>
    [
        HrPermissions.Leaves.ViewOwn,
        HrPermissions.Leaves.Request,
        HrPermissions.Leaves.Cancel,
    ];

    private static async Task SeedRoleAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IEnumerable<string> desired, string roleName, CancellationToken ct)
    {
        // RoleSeeder runs first in HrModule.SeedAsync's own sequence - a missing role here means
        // that ordering was broken, not a normal runtime state.
        AppRole role = await roleManager.FindByNameAsync(roleName)
            ?? throw new InvalidOperationException($"RoleClaimSeeder ran before role '{roleName}' existed.");

        HashSet<string> existing = await db.RoleClaims
            .Where(rc => rc.RoleId == role.Id && rc.ClaimType == PermissionClaim.Type)
            .Select(rc => rc.ClaimValue!)
            .ToHashSetAsync(ct);

        IEnumerable<IdentityRoleClaim<Guid>> toAdd = desired
            .Distinct(StringComparer.Ordinal)
            .Where(p => !existing.Contains(p))
            .Select(p => new IdentityRoleClaim<Guid> { RoleId = role.Id, ClaimType = PermissionClaim.Type, ClaimValue = p });

        db.RoleClaims.AddRange(toAdd);
    }
}
