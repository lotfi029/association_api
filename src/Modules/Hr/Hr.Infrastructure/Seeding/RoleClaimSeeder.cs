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
        await SeedRoleAsync(db, roleManager, registry.All.Select(p => p.Permission), SystemRoleNames.Admin, registry, ct);
        await SeedRoleAsync(db, roleManager, registry.All.Where(p => p.Module == "HR").Select(p => p.Permission), SystemRoleNames.HR, registry, ct);
        await SeedRoleAsync(db, roleManager, ManagerPermissions(), SystemRoleNames.Manager, registry, ct);
        await SeedRoleAsync(db, roleManager, EmployeePermissions(), SystemRoleNames.Employee, registry, ct);

        // Correction, INV-FIX-1/B2/D4: Storekeeper/InventoryManager's own claim seeding moved to
        // InventoryRoleSeeder, which seeds once (a persistent marker) rather than re-asserting
        // every default on every boot the way this method's four system-role calls above still
        // deliberately do - see InventoryRoleSeeder's own doc comment for why the two need
        // different treatment.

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

    /// <summary>Internal, not private, since INV-FIX-1's <c>InventoryRoleSeeder</c> reuses this
    /// exact logic (including the <paramref name="registry"/> existence check below) for
    /// Storekeeper/InventoryManager - one seeding mechanism, not two copies of the same
    /// diff-and-add loop.</summary>
    internal static async Task SeedRoleAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IEnumerable<string> desired, string roleName, IPermissionRegistry registry, CancellationToken ct)
    {
        // RoleSeeder/InventoryRoleSeeder runs first in HrModule.SeedAsync's own sequence - a
        // missing role here means that ordering was broken, not a normal runtime state.
        AppRole role = await roleManager.FindByNameAsync(roleName)
            ?? throw new InvalidOperationException($"RoleClaimSeeder ran before role '{roleName}' existed.");

        List<string> desiredList = [.. desired.Distinct(StringComparer.Ordinal)];

        // INV-FIX-1/B2: every seeded permission string must be a real, currently-declared one.
        // Storekeeper's own list (InventoryRoleSeeder) is bare strings, not symbols - the one
        // place in this codebase where a seeder cannot reference the constants it's seeding
        // (Hr.Infrastructure cannot reference Inventory.Contracts) - so nothing else catches a
        // typo there before it is silently seeded into a live role.
        string? unknown = desiredList.Find(p => !registry.Exists(p));
        if (unknown is not null)
        {
            throw new InvalidOperationException(
                $"Seeder for role '{roleName}' names '{unknown}', which no IPermissionSource declares. " +
                "Fix the typo (or the missing permission definition) before this seeds.");
        }

        HashSet<string> existing = await db.RoleClaims
            .Where(rc => rc.RoleId == role.Id && rc.ClaimType == PermissionClaim.Type)
            .Select(rc => rc.ClaimValue!)
            .ToHashSetAsync(ct);

        IEnumerable<IdentityRoleClaim<Guid>> toAdd = desiredList
            .Where(p => !existing.Contains(p))
            .Select(p => new IdentityRoleClaim<Guid> { RoleId = role.Id, ClaimType = PermissionClaim.Type, ClaimValue = p });

        db.RoleClaims.AddRange(toAdd);
    }
}
