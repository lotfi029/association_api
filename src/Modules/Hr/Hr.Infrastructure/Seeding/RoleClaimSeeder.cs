using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Domain.Identity;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// Default permission claims per system role (FR-ROL-001), read from <see cref="RoleCatalog"/> (RR).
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
/// role-level revocation of something this seeder still lists as a default - or <see cref="RoleCatalog"/>
/// needs editing, the same way any other seeded default is changed.
/// </para>
/// </summary>
internal static class RoleClaimSeeder
{
    public static async Task SeedAsync(HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, CancellationToken ct)
    {
        RoleCatalog.EnsureKnown(registry);
        foreach (DefaultRole role in RoleCatalog.All.Where(r => r.IsSystem))
        {
            await SeedRoleAsync(db, roleManager, RoleCatalog.PermissionsOf(role, registry), role.Name, registry, ct);
        }

        // Correction, INV-FIX-1/B2/D4: Storekeeper/InventoryManager's own claim seeding moved to
        // InventoryRoleSeeder, which seeds once (a persistent marker) rather than re-asserting
        // every default on every boot the way this method's four system-role calls above still
        // deliberately do - see InventoryRoleSeeder's own doc comment for why the two need
        // different treatment.

        await db.SaveChangesAsync(ct);
    }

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

        List<IdentityRoleClaim<Guid>> toAdd = [.. desiredList
            .Where(p => !existing.Contains(p))
            .Select(p => new IdentityRoleClaim<Guid> { RoleId = role.Id, ClaimType = PermissionClaim.Type, ClaimValue = p })];
        if (toAdd.Count == 0)
        {
            return;
        }

        db.RoleClaims.AddRange(toAdd);
        role.ConcurrencyStamp = Guid.NewGuid().ToString(); // a page opened before this start is now on an older state (association_docs#265)
    }
}
