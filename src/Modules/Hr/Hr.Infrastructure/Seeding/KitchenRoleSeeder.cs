using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Persistence;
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
    private const string SeedMarkerV5 = "Seed.KitchenRolesV5";
    private const string SeedMarkerV6 = "Seed.KitchenRolesV6";
    private const string SeedMarkerV7 = "Seed.KitchenRolesV7";
    private const string SeedMarkerV8 = "Seed.KitchenRolesV8";
    private const string SeedMarkerV9 = "Seed.KitchenRolesV9";
    private const string ExtrasApprove = "Kitchen.Extras.Approve";

    /// <summary>FIX-5: the donation-quote permissions, removed from the registry (the quote service is gone).</summary>
    private static readonly string[] RemovedPermissions = ["Kitchen.DonationQuotes.View", "Kitchen.DonationQuotes.Manage"];
    private const string MarkerCategory = "Seed";

    /// <summary>KPW (2026-12-02): planning was removed and a kitchen purchase order has one approval (finance).</summary>
    private const string KitchenPlanningCleanupMarkerV1 = "Seed.KitchenPlanningCleanupV1";
    private static readonly string[] RemovedPlanningPermissions =
    [
        "Kitchen.Plans.View", "Kitchen.Plans.Create", "Kitchen.Plans.Update", "Kitchen.Plans.Approve", "Kitchen.Plans.Delete",
        "Kitchen.Purchases.Approve",
    ];

    /// <summary>KPC (2026-12-02): four kitchen permissions that gated no route.</summary>
    private const string KitchenUnusedCleanupMarkerV1 = "Seed.KitchenUnusedPermissionsCleanupV1";
    private static readonly string[] RemovedUnusedPermissions =
    [
        "Kitchen.MaterialRequests.Create", "Kitchen.MaterialRequests.Reject",
        "Kitchen.MaterialReturns.Create", "Kitchen.MaterialReturns.Cancel",
    ];

    /// <summary>KST (2026-12-03): kitchen staff removed - every holder of a kitchen permission works in every kitchen.</summary>
    private const string KitchenStaffCleanupMarkerV1 = "Seed.KitchenStaffCleanupV1";
    private static readonly string[] RemovedStaffPermissions =
    [
        "Kitchen.Kitchens.AssignStaff", "Kitchen.Kitchens.ViewAll", "Kitchen.Kitchens.OperateAll",
    ];

    /// <summary>Production without kitchens (2026-12-04): kitchens, seasons and production requests are gone, and a delete
    /// never cascades (D11) - delete their permissions everywhere, once.</summary>
    private const string KitchensCleanupMarkerV1 = "Seed.KitchensRemovedCleanupV1";
    private static readonly string[] RemovedKitchenPermissions =
    [
        "Kitchen.Kitchens.View", "Kitchen.Kitchens.Create", "Kitchen.Kitchens.Update", "Kitchen.Kitchens.ChangeStatus",
        "Kitchen.Seasons.View", "Kitchen.Seasons.Manage", "Kitchen.Requests.Delete",
        "Kitchen.Delete.WithEffects", "Kitchen.Delete.ClosedSeason", "Kitchen.Delete.Season", "Kitchen.Delete.Kitchen",
    ];

    private const string SeedMarkerV10 = "Seed.KitchenRolesV10";

    /// <summary>PO-6S (owner, 2026-12-11): the kitchen manages its own purchase orders (kitchen warehouses only).</summary>
    private const string SeedMarkerV11 = "Seed.KitchenRolesV11";

    /// <summary>KLF (2026-12-09): distribution destinations removed - meals go to families, sponsors or general (Bulk).</summary>
    private const string DestinationsCleanupMarkerV1 = "Seed.KitchenDestinationsCleanupV1";
    private static readonly string[] RemovedDestinationPermissions = ["Kitchen.Destinations.View", "Kitchen.Destinations.Manage", "Kitchen.Masters.Delete"];

    /// <summary>KL (owner, 2026-12-05): an extra never needs approval - the approve permission is gone.</summary>
    private const string ExtrasApproveCleanupMarkerV1 = "Seed.ExtrasApproveCleanupV1";
    private static readonly string[] RemovedExtrasPermissions = [ExtrasApprove];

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
                // Production without kitchens: the season permissions are gone - nothing left to grant.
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

        await CleanupRemovedPermissionsAsync(db, timeProvider, logger, CostingCleanupMarkerV1, RemovedPermissions,
            "FIX-5: removed Kitchen.DonationQuotes.View/Manage", ct);

        await SeedV5ExtrasAsync(db, roleManager, registry, timeProvider, logger, ct);

        // KV2-K4: distribution destinations (BRD MD-1). A fresh KitchenManager already holds both through V1's dynamic
        // filter; on an existing database this grants them; the Cook gets View (it picks a destination on a distribution).
        await GrantOnceAsync(
            db, roleManager, registry, timeProvider, SeedMarkerV6,
            "KV2-K4: present means KitchenManager (Kitchen.Destinations.View/Manage) and Cook (Kitchen.Destinations.View) " +
            "were granted the destination permissions once.",
            // KLF: destinations were removed - the step only writes its marker now (a fresh database stays in step).
            [],
            ct);

        // KV2-K8: the batch override at dispatch (MB-5) for KitchenManager (a fresh database's V1 "all Kitchen" filter has it).
        await GrantOnceAsync(
            db, roleManager, registry, timeProvider, SeedMarkerV7,
            "KV2-K8: present means KitchenManager was granted Kitchen.MealDistributions.OverrideBatch once.",
            [(KitchenRoleNames.KitchenManager, ["Kitchen.MealDistributions.OverrideBatch"])],
            ct);

        // KV2-K9 (D8): KitchenManager deletes in every group and with effects; the closed-season / season / kitchen deletes stay Admin
        // only (the V1 filter below leaves them out on a fresh database).
        await GrantOnceAsync(
            db, roleManager, registry, timeProvider, SeedMarkerV8,
            "KV2-K9: present means KitchenManager was granted the group deletes + Kitchen.Delete.WithEffects once (the Admin-only deletes removed).",
            [(KitchenRoleNames.KitchenManager, ["Kitchen.Production.Delete", "Kitchen.Meals.Delete", "Kitchen.MaterialRequests.Delete", "Kitchen.MaterialWriteOffs.Delete", "Kitchen.MaterialReturns.Delete", "Kitchen.MealDistributions.Delete", "Kitchen.MealWaste.Delete", "Kitchen.Extras.Delete"])] /* KLF: Kitchen.Masters.Delete removed */,
            ct);

        // KD-3/KD-4: the kitchen purchase order - KitchenManager approves and receives, the Cook receives (a fresh KitchenManager
        // already holds both through V1's "all Kitchen" filter).
        await GrantOnceAsync(
            db, roleManager, registry, timeProvider, SeedMarkerV9,
            "KD-3: present means KitchenManager (Kitchen.Purchases.Approve/Receive) and Cook (Kitchen.Purchases.Receive) were granted the kitchen purchase permissions once.",
            [
                (KitchenRoleNames.KitchenManager, ["Kitchen.Purchases.Receive"]),
                (KitchenRoleNames.Cook, ["Kitchen.Purchases.Receive"]),
            ],
            ct);

        // KPW: the planning permissions and the kitchen PO approval are gone from the registry - delete them everywhere, once.
        await CleanupRemovedPermissionsAsync(db, timeProvider, logger, KitchenPlanningCleanupMarkerV1, RemovedPlanningPermissions,
            "KPW: removed Kitchen.Plans.* and Kitchen.Purchases.Approve", ct);

        // KPC: four permissions that gated nothing - delete them everywhere, once.
        await CleanupRemovedPermissionsAsync(db, timeProvider, logger, KitchenUnusedCleanupMarkerV1, RemovedUnusedPermissions,
            "KPC: removed Kitchen.MaterialRequests.Create/Reject and Kitchen.MaterialReturns.Create/Cancel", ct);

        // KST: kitchen staff and the cross-kitchen pair are gone - delete them everywhere, once.
        await CleanupRemovedPermissionsAsync(db, timeProvider, logger, KitchenStaffCleanupMarkerV1, RemovedStaffPermissions,
            "KST: removed Kitchen.Kitchens.AssignStaff/ViewAll/OperateAll (kitchen staff removed)", ct);

        // Production without kitchens: kitchens, seasons, requests and the cascade deletes are gone - delete them everywhere, once.
        await CleanupRemovedPermissionsAsync(db, timeProvider, logger, KitchensCleanupMarkerV1, RemovedKitchenPermissions,
            "Production without kitchens: removed Kitchen.Kitchens.*, Kitchen.Seasons.*, Kitchen.Requests.Delete and Kitchen.Delete.*", ct);

        // KL: extras need no approval - delete Kitchen.Extras.Approve everywhere, once (FinanceManager held it through
        // Seed.FinanceRolesV3, which no longer names it).
        await CleanupRemovedPermissionsAsync(db, timeProvider, logger, ExtrasApproveCleanupMarkerV1, RemovedExtrasPermissions,
            "KL: removed Kitchen.Extras.Approve (extras need no approval)", ct);

        // KLF (2026-12-09): distribution destinations («جهات الصرف») were removed - delete their permissions everywhere, once.
        await CleanupRemovedPermissionsAsync(db, timeProvider, logger, DestinationsCleanupMarkerV1, RemovedDestinationPermissions,
            "KLF: removed Kitchen.Destinations.View/Manage and Kitchen.Masters.Delete (distribution destinations removed)", ct);

        // D4: the production settings (default fund and warehouse) - KitchenManager reads and edits them, the Cook reads them
        // (a fresh KitchenManager already holds both through V1's "all Kitchen" filter).
        await GrantOnceAsync(
            db, roleManager, registry, timeProvider, SeedMarkerV10,
            "Production without kitchens: present means KitchenManager (Kitchen.Settings.View/Update) and Cook (Kitchen.Settings.View) were granted the production settings permissions once.",
            [
                (KitchenRoleNames.KitchenManager, ["Kitchen.Settings.View", "Kitchen.Settings.Update"]),
                (KitchenRoleNames.Cook, ["Kitchen.Settings.View"]),
            ],
            ct);

        // PO-6S: purchase-order management from the kitchen pages - KitchenManager only (a fresh KitchenManager already holds it
        // through V1's "all Kitchen" filter, so both databases converge).
        await GrantOnceAsync(
            db, roleManager, registry, timeProvider, SeedMarkerV11,
            "PO-6S: present means KitchenManager was granted Kitchen.Purchases.Manage once.",
            [(KitchenRoleNames.KitchenManager, ["Kitchen.Purchases.Manage"])],
            ct);
    }

    /// <summary>
    /// KX (FR-017, X-D13/X-D17, review C2): <c>Seed.KitchenRolesV5</c>, once, one transaction. KitchenManager gets
    /// <c>Kitchen.Extras.View/Create/Cancel</c> and the Cook <c>Kitchen.Extras.View</c> (X-D1). Then the cleanup: the
    /// dangerous <c>Kitchen.Extras.Approve</c> is deleted from KitchenManager's role claims - on a fresh database V1's
    /// dynamic "every Kitchen permission" filter granted it (V1 is never edited), on an upgraded one it is absent, so both
    /// end the same. FinanceManager's grant is NOT here: this seeder runs before <see cref="FinanceRoleSeeder"/>
    /// (<c>HrModule</c>), so on a fresh database the role wouldn't exist yet and the grant would be lost for good -
    /// it is <c>Seed.FinanceRolesV3</c>. A renamed or deleted role is skipped (the R1 guard).
    /// </summary>
    private static async Task SeedV5ExtrasAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == SeedMarkerV5, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        if (await roleManager.FindByNameAsync(KitchenRoleNames.KitchenManager) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(
                db, roleManager, ["Kitchen.Extras.View", "Kitchen.Extras.Create", "Kitchen.Extras.Cancel"], KitchenRoleNames.KitchenManager, registry, ct);
        }

        if (await roleManager.FindByNameAsync(KitchenRoleNames.Cook) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, ["Kitchen.Extras.View"], KitchenRoleNames.Cook, registry, ct);
        }

        int removed = 0;
        if (await roleManager.FindByNameAsync(KitchenRoleNames.KitchenManager) is { } manager)
        {
            removed = await db.RoleClaims
                .Where(c => c.RoleId == manager.Id && c.ClaimType == PermissionClaim.Type && c.ClaimValue == ExtrasApprove)
                .ExecuteDeleteAsync(ct);
        }

        db.Settings.Add(Setting.Seed(
            SeedMarkerV5, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            $"KX: present means KitchenManager (Kitchen.Extras.View/Create/Cancel) and Cook (Kitchen.Extras.View) were granted " +
            $"once, and Kitchen.Extras.Approve was removed from KitchenManager ({removed} role claim(s)).").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogExtrasSeed(logger, removed);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Seed.KitchenRolesV5: extras granted to KitchenManager/Cook; Kitchen.Extras.Approve removed from KitchenManager ({Removed} role claim(s)).")]
    private static partial void LogExtrasSeed(ILogger logger, int removed);

    /// <summary>
    /// FIX-5 (V7): <c>Seed.CostingCleanupV1</c>. The registry is in-memory and <see cref="RoleClaimSeeder"/> only ever adds, so
    /// the removed donation-quote permissions would stay behind in every table that stores a permission name - and
    /// <c>SetRolePermissions</c> rejects a role whose current list carries an unknown name. Deletes them, once, from ALL of
    /// them: role claims (every role, custom ones included), user claims and user permission overrides (there is no
    /// persisted catalog table - the catalog is the registry). Logs the count per table and keeps it in the marker's
    /// description. Owner-approved deletion (<c>KITCHEN-MEAL-COST-PLAN.md</c> §1). A JWT already issued keeps the claim until
    /// it expires - harmless, no route checks it any more.
    /// </summary>
    private static async Task CleanupRemovedPermissionsAsync(
        HrDbContext db, TimeProvider timeProvider, ILogger logger, string marker, string[] removed, string what, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == marker, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        int roleClaims = await db.RoleClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && removed.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        // FIX-6 (n7d): only permission claims, like the role-claims delete above.
        int userClaims = await db.UserClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && removed.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int overrides = await db.UserPermissionOverrides.Where(o => removed.Contains(o.Permission)).ExecuteDeleteAsync(ct);

        db.Settings.Add(Setting.Seed(
            marker, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            $"{what} - role claims {roleClaims}, user claims {userClaims}, " +
            $"user permission overrides {overrides}.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogCostingCleanup(logger, marker, roleClaims, userClaims, overrides);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "{Marker}: removed permissions - role claims {RoleClaims}, user claims {UserClaims}, user permission overrides {Overrides}.")]
    private static partial void LogCostingCleanup(ILogger logger, string marker, int roleClaims, int userClaims, int overrides);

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

        db.Settings.Add(Setting.Seed(marker, timeProvider.GetUtcNow().ToString("O"), MarkerCategory, description).ValueOrThrow());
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
                KitchenRoleNames.KitchenManager, "كل صلاحيات المطبخ فيما عدا تعيين الطاقم والصلاحيات المشتركة بين المطابخ", "مدير المطبخ").ValueOrThrow());
            ThrowIfFailed(created, KitchenRoleNames.KitchenManager);

            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, KitchenManagerPermissions(registry), KitchenRoleNames.KitchenManager, registry, ct);
        }

        if (!await roleManager.RoleExistsAsync(KitchenRoleNames.Cook))
        {
            IdentityResult created = await roleManager.CreateAsync(AppRole.CreateCustom(
                KitchenRoleNames.Cook, "تحضير الوجبات وتوزيعها - بدون إدارة المطبخ أو طاقمه", "طاهي").ValueOrThrow());
            ThrowIfFailed(created, KitchenRoleNames.Cook);

            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, CookPermissions(), KitchenRoleNames.Cook, registry, ct);
        }

        db.Settings.Add(Setting.Seed(
            SeedMarkerV1,
            timeProvider.GetUtcNow().ToString("O"),
            MarkerCategory,
            "Kitchen K1: present means KitchenManager/Cook and their default claims were seeded " +
            "once. Never re-read after this - a revoked claim, a deleted role, or a renamed role " +
            "all stay that way across every future restart.").ValueOrThrow());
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
    /// matching D-KIT-3), and the Admin-only deletes. (<c>MaterialRequests.Reject</c> was also left out
    /// until KPC removed it.) KST (2026-12-03): the first three are no longer in the registry; their exclusions stay
    /// harmless so the frozen V1 list reads as it did. 43 - 4 = 39 at K1; 49 - 4 = 45 since FIX-5 (KX: the V5 step then removes
    /// <c>Kitchen.Extras.Approve</c> again - see <see cref="SeedV5ExtrasAsync"/>).</summary>
    private static IEnumerable<string> KitchenManagerPermissions(IPermissionRegistry registry) =>
        registry.All
            .Where(p => p.Module == "Kitchen"
                && p.Permission != "Kitchen.Kitchens.AssignStaff"
                && p.Permission != "Kitchen.Kitchens.ViewAll"
                && p.Permission != "Kitchen.Kitchens.OperateAll"
                && p.Permission != "Kitchen.Delete.ClosedSeason"
                && p.Permission != "Kitchen.Delete.Season"
                && p.Permission != "Kitchen.Delete.Kitchen")
            .Select(p => p.Permission);

    /// <summary>Plan §4: view on every entity, plus the actions the plan names (KPC removed
    /// <c>MaterialRequests.Create</c> and <c>MaterialReturns.Create</c>, which gated nothing). Bare strings, not symbols - the same deliberate exception
    /// <see cref="InventoryRoleSeeder.StorekeeperPermissions"/> documents: <c>Hr.Infrastructure</c>
    /// cannot reference <c>Kitchen.Contracts</c>, so <c>KitchenPermissions</c>' symbols are not
    /// reachable from here. <see cref="RoleClaimSeeder.SeedRoleAsync"/>'s own <c>registry.Exists</c>
    /// check is what catches a typo here, since nothing else can.</summary>
    private static IEnumerable<string> CookPermissions() =>
    [
        "Kitchen.Meals.View",
        "Kitchen.MaterialRequests.View",
        "Kitchen.Deliveries.View",
        "Kitchen.Stock.View",
        "Kitchen.MaterialWriteOffs.View",
        "Kitchen.Production.View",
        "Kitchen.MealDistributions.View",
        "Kitchen.MealWaste.View",
        "Kitchen.MaterialReturns.View",
        "Kitchen.Reports.View",
        "Kitchen.Dashboard.View",
        "Kitchen.MaterialRequests.Submit",
        "Kitchen.Deliveries.Receive",
        "Kitchen.Production.Create",
        "Kitchen.Production.Produce",
        "Kitchen.MealDistributions.Create",
        "Kitchen.MealDistributions.Confirm",
        "Kitchen.MealWaste.Create",
        "Kitchen.MaterialWriteOffs.Create",
    ];
}
