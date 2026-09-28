using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Contracts;
using Hr.Domain;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// Kitchen K1 (D-KIT-13). Seeds KitchenManager/Cook and their default claims exactly once, ever -
/// mirroring <see cref="InventoryRoleSeeder"/>'s own single-marker shape (<c>Seed.KitchenRolesV1</c>)
/// rather than <see cref="RoleClaimSeeder"/>'s per-boot reassert. A revoked claim, a deleted role,
/// or a renamed role all stay that way across every future restart, once seeded.
/// <para>
/// <b>R1 (owner review, K0): the marker guard alone is not enough for a step that GRANTS to an
/// already-existing role, only for one that CREATES a role.</b> This seeder only ever creates
/// KitchenManager/Cook (never true of an already-seeded database, since Kitchen is new), so the
/// V1 marker's own "role already exists -&gt; leave claims untouched" branch protects it the same
/// way it protects <see cref="InventoryRoleSeeder"/>'s own V1 step. The R1 finding instead applies
/// to <see cref="InventoryRoleSeeder"/>'s new V3 step (granting Kitchen-adjacent permissions to the
/// EXISTING Storekeeper/InventoryManager roles) - see that method's own doc comment.
/// </para>
/// </summary>
internal static partial class KitchenRoleSeeder
{
    private const string SeedMarkerV1 = "Seed.KitchenRolesV1";
    private const string SeedMarkerV2 = "Seed.KitchenRolesV2";
    private const string SeedMarkerV3 = "Seed.KitchenRolesV3";
    private const string SeedMarkerV4 = "Seed.KitchenRolesV4";
    private const string CostingCleanupMarkerV1 = "Seed.CostingCleanupV1";

    /// <summary>FIX-5: the donation-quote permissions, removed from the registry (the quote service is gone).</summary>
    private static readonly string[] RemovedPermissions = ["Kitchen.DonationQuotes.View", "Kitchen.DonationQuotes.Manage"];
    private const string MarkerCategory = "Seed";

    public static async Task SeedAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (!await db.Settings.AnyAsync(s => s.Key == SeedMarkerV1, ct))
        {
            await SeedRolesOnceAsync(db, roleManager, registry, timeProvider, ct);
        }

        // KS-A1: the kitchen-store permissions for roles seeded before they existed. A fresh
        // database's V1 KitchenManager filter already includes them (a no-op there); Cook's V1 list
        // is fixed, so it gets Store.View only through this step - both databases converge.
        await GrantOnceAsync(
            db, roleManager, registry, timeProvider, SeedMarkerV2,
            "KS-A1: present means KitchenManager (Kitchen.Store.View/Operate) and Cook (Kitchen.Store.View) " +
            "were granted the kitchen-store permissions once.",
            [
                (KitchenRoleNames.KitchenManager, ["Kitchen.Store.View", "Kitchen.Store.Operate"]),
                (KitchenRoleNames.Cook, ["Kitchen.Store.View"]),
            ],
            ct);

        // SE-A1: seasons. Same convergence as V2 - a fresh KitchenManager already holds both through
        // its dynamic V1 filter; Cook gets View only here.
        await GrantOnceAsync(
            db, roleManager, registry, timeProvider, SeedMarkerV3,
            "SE-A1: present means KitchenManager (Kitchen.Seasons.View/Manage) and Cook (Kitchen.Seasons.View) " +
            "were granted the season permissions once.",
            [
                (KitchenRoleNames.KitchenManager, ["Kitchen.Seasons.View", "Kitchen.Seasons.Manage"]),
                (KitchenRoleNames.Cook, ["Kitchen.Seasons.View"]),
            ],
            ct);

        // MC-A1: costing is management-only - KitchenManager both, the Cook none. FIX-5 removed the two donation-quote
        // permissions from this list: SeedRoleAsync throws on a name the registry no longer declares (a fresh database).
        await GrantOnceAsync(
            db, roleManager, registry, timeProvider, SeedMarkerV4,
            "MC-A1: present means KitchenManager was granted Kitchen.Costing.View/Manage once (the Cook gets none).",
            [
                (KitchenRoleNames.KitchenManager, ["Kitchen.Costing.View", "Kitchen.Costing.Manage"]),
            ],
            ct);

        await CleanupRemovedPermissionsAsync(db, timeProvider, logger, ct);
    }

    /// <summary>
    /// FIX-5 (V7): <c>Seed.CostingCleanupV1</c>. The registry is in-memory and <see cref="RoleClaimSeeder"/> only ever adds, so
    /// the removed donation-quote permissions would stay behind in every table that stores a permission name - and
    /// <c>SetRolePermissions</c> rejects a role whose current list carries an unknown name. Deletes them, once, from ALL of
    /// them: role claims (every role, custom ones included), user claims and user permission overrides (there is no
    /// persisted catalog table - the catalog is the registry). Logs the count per table and keeps it in the marker's
    /// description. Owner-approved deletion (<c>KITCHEN-MEAL-COST-PLAN.md</c> §1). A JWT already issued keeps the claim until
    /// it expires - harmless, no route checks it any more.
    /// </summary>
    private static async Task CleanupRemovedPermissionsAsync(HrDbContext db, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == CostingCleanupMarkerV1, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        int roleClaims = await db.RoleClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedPermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        // FIX-6 (n7d): only permission claims, like the role-claims delete above.
        int userClaims = await db.UserClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedPermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int overrides = await db.UserPermissionOverrides.Where(o => RemovedPermissions.Contains(o.Permission)).ExecuteDeleteAsync(ct);

        db.Settings.Add(Setting.Seed(
            CostingCleanupMarkerV1, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            $"FIX-5: removed Kitchen.DonationQuotes.View/Manage - role claims {roleClaims}, user claims {userClaims}, " +
            $"user permission overrides {overrides}."));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogCostingCleanup(logger, roleClaims, userClaims, overrides);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Seed.CostingCleanupV1: removed the donation-quote permissions - role claims {RoleClaims}, user claims {UserClaims}, user permission overrides {Overrides}.")]
    private static partial void LogCostingCleanup(ILogger logger, int roleClaims, int userClaims, int overrides);

    /// <summary>A versioned grant step (the InventoryRoleSeeder V2/V3 pattern): each named role that
    /// still exists (a renamed or deleted one is skipped) gets the listed permissions that it lacks,
    /// then the marker is written - one transaction, never re-run.</summary>
    private static async Task GrantOnceAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider,
        string marker, string description, IReadOnlyList<(string Role, string[] Permissions)> grants, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == marker, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        foreach ((string role, string[] permissions) in grants)
        {
            if (await roleManager.FindByNameAsync(role) is not null)
            {
                await RoleClaimSeeder.SeedRoleAsync(db, roleManager, permissions, role, registry, ct);
            }
        }

        db.Settings.Add(Setting.Seed(marker, timeProvider.GetUtcNow().ToString("O"), MarkerCategory, description));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static async Task SeedRolesOnceAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, CancellationToken ct)
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

        if (!await roleManager.RoleExistsAsync(KitchenRoleNames.KitchenManager))
        {
            IdentityResult created = await roleManager.CreateAsync(AppRole.CreateCustom(
                KitchenRoleNames.KitchenManager, "كل صلاحيات المطبخ فيما عدا تعيين الطاقم والصلاحيات المشتركة بين المطابخ", "مدير المطبخ"));
            ThrowIfFailed(created, KitchenRoleNames.KitchenManager);

            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, KitchenManagerPermissions(registry), KitchenRoleNames.KitchenManager, registry, ct);
        }

        if (!await roleManager.RoleExistsAsync(KitchenRoleNames.Cook))
        {
            IdentityResult created = await roleManager.CreateAsync(AppRole.CreateCustom(
                KitchenRoleNames.Cook, "تحضير الوجبات وتوزيعها - بدون إدارة المطبخ أو طاقمه", "طاهي"));
            ThrowIfFailed(created, KitchenRoleNames.Cook);

            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, CookPermissions(), KitchenRoleNames.Cook, registry, ct);
        }

        db.Settings.Add(Setting.Seed(
            SeedMarkerV1,
            timeProvider.GetUtcNow().ToString("O"),
            MarkerCategory,
            "Kitchen K1: present means KitchenManager/Cook and their default claims were seeded " +
            "once. Never re-read after this - a revoked claim, a deleted role, or a renamed role " +
            "all stay that way across every future restart."));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>INV-FIX-7/R5's own pattern, ported: a failed create must not silently fall
    /// through to seeding claims for a role that doesn't exist.</summary>
    private static void ThrowIfFailed(IdentityResult result, string roleName)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to create role '{roleName}': {string.Join("; ", result.Errors.Select(e => e.Description))}");
        }
    }

    /// <summary>D-KIT-22 (owner decision, K0 planning): every Kitchen permission EXCEPT
    /// <c>AssignStaff</c> (staff visibility itself), <c>ViewAll</c>/<c>OperateAll</c> (the
    /// cross-kitchen escalation pair - a manager sees and operates only the kitchens they staff,
    /// matching D-KIT-3), and <c>MaterialRequests.Reject</c> (an Inventory-staff action, K0
    /// disagreement 7). 43 - 4 = 39.</summary>
    private static IEnumerable<string> KitchenManagerPermissions(IPermissionRegistry registry) =>
        registry.All
            .Where(p => p.Module == "Kitchen"
                && p.Permission != "Kitchen.Kitchens.AssignStaff"
                && p.Permission != "Kitchen.Kitchens.ViewAll"
                && p.Permission != "Kitchen.Kitchens.OperateAll"
                && p.Permission != "Kitchen.MaterialRequests.Reject")
            .Select(p => p.Permission);

    /// <summary>Plan §4: view on every entity, plus the 9 actions the plan names, plus
    /// <c>MaterialReturns.Create</c> (D-KIT-17/18's own returns-in-v1 amendment, not in the
    /// plan's original list) = 23. Bare strings, not symbols - the same deliberate exception
    /// <see cref="InventoryRoleSeeder.StorekeeperPermissions"/> documents: <c>Hr.Infrastructure</c>
    /// cannot reference <c>Kitchen.Contracts</c>, so <c>KitchenPermissions</c>' symbols are not
    /// reachable from here. <see cref="RoleClaimSeeder.SeedRoleAsync"/>'s own <c>registry.Exists</c>
    /// check is what catches a typo here, since nothing else can.</summary>
    private static IEnumerable<string> CookPermissions() =>
    [
        "Kitchen.Kitchens.View",
        "Kitchen.Meals.View",
        "Kitchen.MaterialRequests.View",
        "Kitchen.Deliveries.View",
        "Kitchen.Stock.View",
        "Kitchen.MaterialWriteOffs.View",
        "Kitchen.Plans.View",
        "Kitchen.Production.View",
        "Kitchen.MealDistributions.View",
        "Kitchen.MealWaste.View",
        "Kitchen.MaterialReturns.View",
        "Kitchen.Reports.View",
        "Kitchen.Dashboard.View",
        "Kitchen.MaterialRequests.Create",
        "Kitchen.MaterialRequests.Submit",
        "Kitchen.Deliveries.Receive",
        "Kitchen.Production.Create",
        "Kitchen.Production.Produce",
        "Kitchen.MealDistributions.Create",
        "Kitchen.MealDistributions.Confirm",
        "Kitchen.MealWaste.Create",
        "Kitchen.MaterialWriteOffs.Create",
        "Kitchen.MaterialReturns.Create",
    ];
}
