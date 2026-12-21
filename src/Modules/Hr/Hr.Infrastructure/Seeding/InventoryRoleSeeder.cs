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
/// INV-FIX-1/B2/D4. Seeds Storekeeper/InventoryManager (FR-PER-INV-003) and their default claims
/// exactly once, ever - unlike every other role this codebase seeds, which re-assert their default
/// claims on every boot (<see cref="RoleClaimSeeder"/>'s own documented behaviour, unchanged here).
/// <para>
/// <b>Why these two need different treatment.</b> The review that found B2 (originally
/// <c>RoleAccessRails</c>-adjacent doc text claiming "never re-creates one it finds missing," which
/// was false) confirmed the effect by hand: revoking <c>Inventory.Receipts.Cancel</c> from
/// Storekeeper and restarting silently restored it. FR-PER-INV-003 itself calls these two "a
/// starting point" - editable, not a fixed default an admin fights on every restart. The 4 SYSTEM
/// roles (<see cref="RoleSeeder"/>) keep the opposite, re-assert-every-boot behaviour deliberately
/// - that IS their documented contract (RoleClaimSeeder's own doc comment), not a bug shared with
/// these two.
/// </para>
/// <para>
/// <b>The marker is a persistent <see cref="Setting"/> row, not an existence check.</b> A plain
/// "does the role exist" check (what the old code effectively had) cannot distinguish "never
/// created" from "an admin deliberately deleted it" - both look identical on the next boot. Key
/// <c>Seed.InventoryRolesV1</c>, category <c>Seed</c>: once present, this seeder never looks at
/// the roles or their claims again, so a revoked claim stays revoked, a deleted role stays deleted,
/// and a renamed role is never duplicated under its old name.
/// </para>
/// <para>
/// <b>A second, distinct marker (<c>Seed.InventoryRolesV2</c>) closes a narrower gap:</b> a
/// database that ran the OLD per-boot-reassert seeder before this session (this repository's own
/// dev database is exactly this case, from N9's own live verification) already has both roles with
/// their pre-<c>Warehouses.OperateAll</c> claim sets - V1 alone would freeze InventoryManager
/// WITHOUT the new permission, since V1's own "role already exists -&gt; leave claims untouched"
/// branch never runs for an already-seeded role. V2 grants exactly one thing, exactly once: if
/// InventoryManager exists and still holds <c>Stock.ViewAllWarehouses</c> (i.e. it was seeded
/// before this session), it also gets <c>Warehouses.OperateAll</c> - otherwise D2's own read/write
/// split would silently strip InventoryManager's cross-warehouse writes on any database seeded
/// before this session, the exact regression D2 was meant to avoid introducing.
/// </para>
/// </summary>
internal static partial class InventoryRoleSeeder
{
    private const string SeedMarkerV1 = "Seed.InventoryRolesV1";
    private const string SeedMarkerV2 = "Seed.InventoryRolesV2";
    private const string SeedMarkerV3 = "Seed.InventoryRolesV3";
    private const string SeedMarkerV4 = "Seed.InventoryRolesV4";
    private const string SeedMarkerV5 = "Seed.InventoryRolesV5";
    private const string SeedMarkerV6 = "Seed.InventoryRolesV6";
    private const string NeedsCleanupMarkerV1 = "Seed.NeedsCleanupV1";
    private const string Inv3BatchesCleanupMarkerV1 = "Seed.Inv3BatchesCleanupV1";
    private const string WarehouseKeepersCleanupMarkerV1 = "Seed.WarehouseKeepersCleanupV1";

    /// <summary>KL-A6: warehouse keepers are removed - any holder of an inventory permission sees and manages every
    /// warehouse, so the keeper grant and the two all-warehouse grants are gone.</summary>
    private static readonly string[] RemovedWarehouseScopePermissions =
        ["Inventory.Warehouses.AssignKeeper", "Inventory.Warehouses.OperateAll", "Inventory.Stock.ViewAllWarehouses"];

    /// <summary>INV3 P6: the batch permissions - no batches in V3 (obsolete, hidden from the catalog).</summary>
    private static readonly string[] RemovedBatchPermissions = ["Inventory.Batches.View", "Inventory.Batches.OverrideAllocation"];
    private const string InventorySimplifyGrantsMarkerV1 = "Seed.InventorySimplifyGrantsV1";
    private const string BeneficiaryAttachmentsMarkerV1 = "Seed.BeneficiaryAttachmentsV1";
    private const string BeneficiaryDeleteMarkerV1 = "Seed.BeneficiaryDeleteV1";
    private const string NeedDeleteMarkerV1 = "Seed.NeedDeleteV1";
    private const string FamiliesMarkerV1 = "Seed.FamiliesV1";
    private const string FamilyExportMarkerV1 = "Seed.FamilyExportV1";
    private const string LendingMarkerV1 = "Seed.LendingV1";
    private const string InventorySimplifyMarkerV1 = "Seed.InventorySimplifyV1";

    /// <summary>BS-A1: the permissions that went with the Needs feature.</summary>
    private static readonly string[] RemovedNeedsPermissions =
    [
        "Inventory.Needs.View", "Inventory.Needs.Create", "Inventory.Needs.Update", "Inventory.Needs.ChangeStatus",
        "Inventory.Needs.Cancel", "Inventory.Distributions.OverrideEntitlement",
    ];
    private const string MarkerCategory = "Seed";

    public static async Task SeedAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        // INV-FIX-7/R5: each marker step is one atomic unit - role creation (via roleManager,
        // which auto-saves on the SAME HrDbContext/connection), its claims, and the marker itself
        // all commit together or not at all. Before this fix, roleManager.CreateAsync committed
        // the role immediately on its own, separate from the later db.SaveChangesAsync that wrote
        // the claims and the marker together - a crash or exception in between left the role
        // created with NO claims and no marker, and the next boot's "role already exists" branch
        // then never re-added the missing claims, silently freezing an empty role forever.
        if (!await db.Settings.AnyAsync(s => s.Key == SeedMarkerV1, ct))
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

            await SeedRolesOnceAsync(db, roleManager, registry, ct);
            db.Settings.Add(Setting.Seed(
                SeedMarkerV1,
                timeProvider.GetUtcNow().ToString("O"),
                MarkerCategory,
                "INV-FIX-1/B2/D4: present means Storekeeper/InventoryManager and their default " +
                "claims were seeded once. Never re-read after this - a revoked claim, a deleted " +
                "role, or a renamed role all stay that way across every future restart.").ValueOrThrow());
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        if (!await db.Settings.AnyAsync(s => s.Key == SeedMarkerV2, ct))
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

            await GrantOperateAllToExistingInventoryManagerAsync(db, roleManager, registry, ct);
            db.Settings.Add(Setting.Seed(
                SeedMarkerV2,
                timeProvider.GetUtcNow().ToString("O"),
                MarkerCategory,
                "INV-FIX-1/C4: present means an InventoryManager role seeded before " +
                "Warehouses.OperateAll existed (still holding Stock.ViewAllWarehouses) was granted " +
                "OperateAll once, so D2's read/write split does not silently strip its " +
                "cross-warehouse writes on an already-seeded database.").ValueOrThrow());
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        if (!await db.Settings.AnyAsync(s => s.Key == SeedMarkerV3, ct))
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

            await GrantKitchenPermissionsToExistingRolesAsync(db, roleManager, registry, ct);
            db.Settings.Add(Setting.Seed(
                SeedMarkerV3,
                timeProvider.GetUtcNow().ToString("O"),
                MarkerCategory,
                "Kitchen K1/D-KIT-13: present means Storekeeper/InventoryManager were granted the " +
                "new Kitchen-adjacent permissions once (Inventory.StockEntries.* since INV2-S6, formerly KitchenIssues/" +
                "KitchenReturns.*; Kitchen.Kitchens.View for Storekeeper; the same plus " +
                "Kitchen.MaterialRequests.View/Reject for InventoryManager), so a database seeded " +
                "before the Kitchen module existed does not silently miss them.").ValueOrThrow());
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        if (!await db.Settings.AnyAsync(s => s.Key == SeedMarkerV4, ct))
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

            // KS-A1: purchase orders. A fresh InventoryManager's V1 filter already includes them;
            // Storekeeper's V1 list is fixed, so it gets them only here - both databases converge.
            foreach (string role in new[] { InventoryRoleNames.Storekeeper, InventoryRoleNames.InventoryManager })
            {
                if (await roleManager.FindByNameAsync(role) is not null)
                {
                    await RoleClaimSeeder.SeedRoleAsync(
                        db, roleManager, ["Inventory.PurchaseOrders.View", "Inventory.PurchaseOrders.Manage"], role, registry, ct);
                }
            }

            db.Settings.Add(Setting.Seed(
                SeedMarkerV4,
                timeProvider.GetUtcNow().ToString("O"),
                MarkerCategory,
                "KS-A1: present means Storekeeper and InventoryManager were granted " +
                "Inventory.PurchaseOrders.View/Manage once.").ValueOrThrow());
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        if (!await db.Settings.AnyAsync(s => s.Key == SeedMarkerV5, ct))
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

            // SE-A1: InventoryManager sees the season context on purchase orders and receipts. A Kitchen
            // permission, so the V1 Inventory filter never includes it - fresh and dev both get it here.
            if (await roleManager.FindByNameAsync(InventoryRoleNames.InventoryManager) is not null)
            {
                await RoleClaimSeeder.SeedRoleAsync(
                    db, roleManager, [] /* Production without kitchens: Kitchen.Seasons.View removed */, InventoryRoleNames.InventoryManager, registry, ct);
            }

            db.Settings.Add(Setting.Seed(
                SeedMarkerV5,
                timeProvider.GetUtcNow().ToString("O"),
                MarkerCategory,
                "SE-A1: present means InventoryManager was granted Kitchen.Seasons.View once.").ValueOrThrow());
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        if (!await db.Settings.AnyAsync(s => s.Key == SeedMarkerV6, ct))
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

            // MC-A1: InventoryManager sees ingredient prices next to purchasing.
            if (await roleManager.FindByNameAsync(InventoryRoleNames.InventoryManager) is not null)
            {
                await RoleClaimSeeder.SeedRoleAsync(
                    db, roleManager, ["Kitchen.Costing.View"], InventoryRoleNames.InventoryManager, registry, ct);
            }

            db.Settings.Add(Setting.Seed(
                SeedMarkerV6,
                timeProvider.GetUtcNow().ToString("O"),
                MarkerCategory,
                "MC-A1: present means InventoryManager was granted Kitchen.Costing.View once.").ValueOrThrow());
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        await CleanupNeedsPermissionsAsync(db, timeProvider, logger, ct);
        await CleanupInv3BatchPermissionsAsync(db, timeProvider, logger, ct);
        await GrantBeneficiaryAttachmentsAsync(db, roleManager, registry, timeProvider, logger, ct);
        await KeepAdminOnlyOnceAsync(db, roleManager, timeProvider, logger, new(
            BeneficiaryDeleteMarkerV1, "Inventory.Beneficiaries.Delete", "BS-A4: Inventory.Beneficiaries.Delete kept Admin only"), ct);
        await KeepAdminOnlyOnceAsync(db, roleManager, timeProvider, logger, new(
            NeedDeleteMarkerV1, "Inventory.Beneficiaries.Needs.Delete", "NWF: Inventory.Beneficiaries.Needs.Delete kept Admin only"), ct);
        await GrantFamiliesAsync(db, roleManager, registry, timeProvider, logger, ct);
        await GrantToUpdateHoldersOnceAsync(
            db, roleManager, registry, timeProvider, logger, FamilyExportMarkerV1, ["Inventory.Beneficiaries.Export"],
            "FC A4: granted Beneficiaries.Export to the roles holding Beneficiaries.Update", ct);
        await GrantLendingOnceAsync(db, roleManager, registry, timeProvider, logger, ct);
        await GrantInventorySimplifyOnceAsync(db, roleManager, registry, timeProvider, logger, ct);

        // INV3 P2: item attributes (the variant axes). Roles that may create items manage attributes; roles that see
        // items see them. Admin gets both through RoleClaimSeeder's registry list.
        await GrantToHoldersOnceAsync(db, roleManager, registry, timeProvider, logger, "Seed.Inv3ItemAttributesManageV1", "Inventory.Products.Create",
            ["Inventory.ItemAttributes.View", "Inventory.ItemAttributes.Create", "Inventory.ItemAttributes.Update"],
            "INV3 P2: ItemAttributes.View/Create/Update to the roles holding Products.Create", ct);
        await GrantToHoldersOnceAsync(db, roleManager, registry, timeProvider, logger, "Seed.Inv3ItemAttributesViewV1", "Inventory.Products.View",
            ["Inventory.ItemAttributes.View"], "INV3 P2: ItemAttributes.View to the roles holding Products.View", ct);
        // INV3 P3: the five documents. PR/SI/ST keep StockEntries.*, SA keeps StockCounts.*; the opening balance (an INV2
        // opening count before) goes to the roles that submitted counts; the over-receipt and the adjustment approval are
        // manager-level (the roles holding Warehouses.OperateAll).
        await GrantToHoldersOnceAsync(db, roleManager, registry, timeProvider, logger, "Seed.Inv3OpeningBalancesV1", "Inventory.StockCounts.Submit",
            ["Inventory.OpeningBalances.View", "Inventory.OpeningBalances.Create", "Inventory.OpeningBalances.Submit", "Inventory.OpeningBalances.Cancel"],
            "INV3 P3: OpeningBalances.* to the roles holding StockCounts.Submit", ct);
        await GrantToHoldersOnceAsync(db, roleManager, registry, timeProvider, logger, "Seed.Inv3OpeningBalancesViewV1", "Inventory.StockCounts.View",
            ["Inventory.OpeningBalances.View"], "INV3 P3: OpeningBalances.View to the roles holding StockCounts.View", ct);
        // KLF L5: Warehouses.OperateAll was removed at KL-A6, so on a fresh database no role holds it and this step grants nothing;
        // InventoryManager gets both through its V1 "every Inventory permission" seed instead. On older databases the marker already
        // ran while the name still existed. Never key a new step on a removed name.
        await GrantToHoldersOnceAsync(db, roleManager, registry, timeProvider, logger, "Seed.Inv3ManagerDocumentsV1", "Inventory.Warehouses.OperateAll",
            ["Inventory.Receipts.OverReceive"], // APPROVALS-REMOVED: Adjustments.Approve is gone
            "INV3 P3: Adjustments.Approve and Receipts.OverReceive to the roles holding Warehouses.OperateAll", ct);
        // SPN: the sponsorship engine («الكفالات»). The roles that edit beneficiaries run it day to day: they view, manage,
        // approve need costs, record payments, prepare orders, export and edit its settings. Payment and order approval go
        // to FinanceManager (FinanceRoleSeeder's Seed.FinanceRolesV5), never here.
        await GrantToHoldersOnceAsync(db, roleManager, registry, timeProvider, logger, "Seed.SponsorEngineV1", "Inventory.Beneficiaries.Update",
            ["Beneficiaries.Sponsorships.View", "Beneficiaries.Sponsorships.Manage",
             "Beneficiaries.SponsorPayments.Record", "Beneficiaries.SponsorOrders.Prepare", "Beneficiaries.Sponsorships.Export",
             "Beneficiaries.Sponsorships.Settings"],
            "SPN: the sponsorship engine to the roles holding Beneficiaries.Update", ct);
        await RemoveInventorySimplifiedPermissionsAsync(db, roleManager, registry, timeProvider, logger, ct);
        // KL-A6: last, so no earlier one-time step on an older database can put a removed name back.
        await CleanupWarehouseKeeperPermissionsAsync(db, timeProvider, logger, ct);
    }

    /// <summary>
    /// KL-A6: <c>Seed.WarehouseKeepersCleanupV1</c> - deletes <c>Inventory.Warehouses.AssignKeeper</c>,
    /// <c>Inventory.Warehouses.OperateAll</c> and <c>Inventory.Stock.ViewAllWarehouses</c> once from role claims (every role),
    /// user claims and user permission overrides (the <c>Seed.NeedsCleanupV1</c> shape), counts logged and kept in the marker.
    /// </summary>
    private static async Task CleanupWarehouseKeeperPermissionsAsync(HrDbContext db, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == WarehouseKeepersCleanupMarkerV1, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        int roleClaims = await db.RoleClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedWarehouseScopePermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int userClaims = await db.UserClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedWarehouseScopePermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int overrides = await db.UserPermissionOverrides.Where(o => RemovedWarehouseScopePermissions.Contains(o.Permission)).ExecuteDeleteAsync(ct);

        db.Settings.Add(Setting.Seed(
            WarehouseKeepersCleanupMarkerV1, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            $"KL-A6: removed Warehouses.AssignKeeper/OperateAll and Stock.ViewAllWarehouses - role claims {roleClaims}, " +
            $"user claims {userClaims}, user permission overrides {overrides}.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogWarehouseKeepersCleanup(logger, roleClaims, userClaims, overrides);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Seed.WarehouseKeepersCleanupV1: removed the warehouse keeper permissions - role claims {RoleClaims}, user claims {UserClaims}, overrides {Overrides}.")]
    private static partial void LogWarehouseKeepersCleanup(ILogger logger, int roleClaims, int userClaims, int overrides);

    /// <summary>INV2-S6 (A5): the old document permission names - every <see cref="InventorySimplifyMap"/> "Old" name. The
    /// registry no longer declares them.</summary>
    private static string[] RemovedDocumentPermissions => [.. InventorySimplifyMap.Select(m => m.Old).Distinct()];

    /// <summary>
    /// INV2-S6 (A5): <c>Seed.InventorySimplifyV1</c> - removes the old document permissions, once, from role claims (every
    /// role), user claims and user permission overrides, after <c>Seed.InventorySimplifyGrantsV1</c> copied each holder to
    /// the new names (it runs first, in the same boot on a database that has neither marker). The BS-A1
    /// <see cref="CleanupNeedsPermissionsAsync"/> shape: counts logged per table and kept in the marker's description.
    /// </summary>
    private static async Task RemoveInventorySimplifiedPermissionsAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == InventorySimplifyMarkerV1, ct)
            || !await db.Settings.AnyAsync(s => s.Key == InventorySimplifyGrantsMarkerV1, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        DateTimeOffset now = timeProvider.GetUtcNow();
        string[] removed = RemovedDocumentPermissions;

        // Review P-2: copy anything added to an old name since the grants boot (idempotent).
        (int copiedRoles, int copiedUserClaims, int copiedGrants) = await CopyToNewNamesAsync(db, roleManager, registry, now, ct);

        // Review P-1: a live DENY on an old permission must not be lost (a role's mapped claim would grant it back). Each new
        // permission is denied to the user when they deny any old permission that maps to it and hold no override on the new
        // name yet - the narrower reading (reject rather than allow); the denied names are listed in the marker.
        var denies = await db.UserPermissionOverrides
            .Where(o => !o.IsGranted && removed.Contains(o.Permission) && (o.ExpiresAt == null || o.ExpiresAt > now))
            .Select(o => new { o.UserId, o.Permission, o.GrantedById, o.ExpiresAt })
            .ToListAsync(ct);
        List<string> carried = [];
        foreach (var user in denies.GroupBy(o => o.UserId))
        {
            foreach (string deny in InventorySimplifyMap.Where(m => user.Any(o => o.Permission == m.Old)).Select(m => m.New).Distinct())
            {
                var source = user.First(o => InventorySimplifyMap.Any(m => m.Old == o.Permission && m.New == deny));
                string reason = $"INV2: mapped from the deny on {source.Permission}";
                UserPermissionOverride? existing = await db.UserPermissionOverrides
                    .FirstOrDefaultAsync(o => o.UserId == user.Key && o.Permission == deny, ct);
                if (existing is null)
                {
                    db.UserPermissionOverrides.Add(UserPermissionOverride.Deny(
                        user.Key, deny, source.GrantedById, reason, now, source.ExpiresAt).ValueOrThrow());
                }
                else if (!existing.IsGranted && existing.IsLive(now))
                {
                    continue; // already denied
                }
                else
                {
                    // Z review: a grant on the new name (copied above from a sibling old name's grant, or a lapsed row)
                    // must not swallow the deny - the deny wins (P-1, the narrower reading).
                    existing.ChangeGrant(false, reason, source.GrantedById, source.ExpiresAt, now).ThrowIfFailed();
                }

                carried.Add($"{user.Key}:{deny}");
            }
        }

        await db.SaveChangesAsync(ct);
        int roleClaims = await db.RoleClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedDocumentPermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int userClaims = await db.UserClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedDocumentPermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int overrides = await db.UserPermissionOverrides.Where(o => RemovedDocumentPermissions.Contains(o.Permission)).ExecuteDeleteAsync(ct);

        db.Settings.Add(Setting.Seed(
            InventorySimplifyMarkerV1, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            $"INV2-S6: removed the old document permissions ({RemovedDocumentPermissions.Length}) - role claims {roleClaims}, " +
            $"user claims {userClaims}, user permission overrides {overrides}; copied first: role claims {copiedRoles}, user claims " +
            $"{copiedUserClaims}, grants {copiedGrants}; denies carried {carried.Count}" +
            (carried.Count == 0 ? "." : $" ({string.Join(", ", carried)}).")).ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogInventorySimplifyRemoval(logger, roleClaims, userClaims, overrides);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Seed.InventorySimplifyV1: removed old document permissions - role claims {RoleClaims}, user claims {UserClaims}, overrides {Overrides}.")]
    private static partial void LogInventorySimplifyRemoval(ILogger logger, int roleClaims, int userClaims, int overrides);

    /// <summary>INV2 plan §4: old document permission → the new one it maps to. Bare strings (Hr has no reference to
    /// Inventory.Contracts). Adjustments.View also maps to StockCounts.View (two rows).</summary>
    private static readonly (string Old, string New)[] InventorySimplifyMap =
    [
        ("Inventory.Receipts.View", "Inventory.StockEntries.View"),
        ("Inventory.Distributions.View", "Inventory.StockEntries.View"),
        ("Inventory.Returns.View", "Inventory.StockEntries.View"),
        ("Inventory.Transfers.View", "Inventory.StockEntries.View"),
        ("Inventory.Adjustments.View", "Inventory.StockEntries.View"),
        ("Inventory.KitchenIssues.View", "Inventory.StockEntries.View"),
        ("Inventory.KitchenReturns.View", "Inventory.StockEntries.View"),
        ("Inventory.Adjustments.View", "Inventory.StockCounts.View"),
        ("Inventory.Receipts.Create", "Inventory.StockEntries.Create"),
        ("Inventory.Receipts.Update", "Inventory.StockEntries.Create"),
        ("Inventory.Distributions.Create", "Inventory.StockEntries.Create"),
        ("Inventory.Distributions.Update", "Inventory.StockEntries.Create"),
        ("Inventory.Returns.Create", "Inventory.StockEntries.Create"),
        ("Inventory.Transfers.Create", "Inventory.StockEntries.Create"),
        ("Inventory.KitchenIssues.Create", "Inventory.StockEntries.Create"),
        ("Inventory.Receipts.Confirm", "Inventory.StockEntries.Submit"),
        ("Inventory.Distributions.Confirm", "Inventory.StockEntries.Submit"),
        ("Inventory.Returns.Confirm", "Inventory.StockEntries.Submit"),
        ("Inventory.Transfers.Dispatch", "Inventory.StockEntries.Submit"),
        ("Inventory.KitchenIssues.Confirm", "Inventory.StockEntries.Submit"),
        ("Inventory.Transfers.Receive", "Inventory.StockEntries.Receive"),
        ("Inventory.KitchenReturns.Receive", "Inventory.StockEntries.Receive"),
        ("Inventory.Receipts.Cancel", "Inventory.StockEntries.Cancel"),
        ("Inventory.Distributions.Cancel", "Inventory.StockEntries.Cancel"),
        ("Inventory.Returns.Cancel", "Inventory.StockEntries.Cancel"),
        ("Inventory.Transfers.Cancel", "Inventory.StockEntries.Cancel"),
        ("Inventory.KitchenIssues.Cancel", "Inventory.StockEntries.Cancel"),
        ("Inventory.Distributions.AttachProof", "Inventory.StockEntries.Attach"),
        ("Inventory.Adjustments.Create", "Inventory.StockCounts.Create"),
        ("Inventory.Adjustments.Confirm", "Inventory.StockCounts.Submit"),
    ];

    /// <summary>
    /// INV2 (owner amendment A5): <c>Seed.InventorySimplifyGrantsV1</c>, once, one transaction, ADD-ONLY. Every role,
    /// user claim and live grant override holding an old document permission gets the mapped new one (plan §4); nothing
    /// is removed (S6's <c>Seed.InventorySimplifyV1</c> removes the old names). A deny override is NOT copied: one old
    /// deny (e.g. Receipts.View) mapped onto StockEntries.View would hide every kind of entry - the widening plan §4 and P6
    /// accept is the grant side only. Counts per table go to the log and the marker's description.
    /// </summary>
    private static async Task GrantInventorySimplifyOnceAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == InventorySimplifyGrantsMarkerV1, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        DateTimeOffset now = timeProvider.GetUtcNow();
        (int roleGrants, int userClaimGrants, int overrideGrants) = await CopyToNewNamesAsync(db, roleManager, registry, now, ct);

        db.Settings.Add(Setting.Seed(
            InventorySimplifyGrantsMarkerV1, now.ToString("O"), MarkerCategory,
            $"INV2-S2 (A5): granted the stock entry/count permissions mapped from the old document ones - role claims {roleGrants}, " +
            $"user claims {userClaimGrants}, user permission overrides {overrideGrants}. Nothing removed.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogInventorySimplifyGrants(logger, roleGrants, userClaimGrants, overrideGrants);
    }

    /// <summary>INV2 (A5): adds the mapped new permission to every role claim, user claim and live grant override that holds an
    /// old document permission and lacks it. Idempotent (adds only what is missing); shared by the grants step (S2) and the
    /// removal step (S6 review P-2: an old permission added after the grants boot is copied before it is deleted).</summary>
    private static async Task<(int Roles, int UserClaims, int Overrides)> CopyToNewNamesAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, DateTimeOffset now, CancellationToken ct)
    {
        string[] oldNames = [.. InventorySimplifyMap.Select(m => m.Old).Distinct()];

        // Roles.
        int roleGrants = 0;
        var roleHolds = await db.RoleClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && oldNames.Contains(c.ClaimValue!))
            .Join(db.Roles, c => c.RoleId, r => r.Id, (c, r) => new { RoleName = r.Name!, r.Id, c.ClaimValue })
            .ToListAsync(ct);
        foreach (var role in roleHolds.GroupBy(r => (r.RoleName, r.Id)).OrderBy(g => g.Key.RoleName))
        {
            string[] wanted = [.. InventorySimplifyMap.Where(m => role.Any(h => h.ClaimValue == m.Old)).Select(m => m.New).Distinct()];
            List<string> has = await db.RoleClaims
                .Where(c => c.RoleId == role.Key.Id && c.ClaimType == PermissionClaim.Type && wanted.Contains(c.ClaimValue!))
                .Select(c => c.ClaimValue!).ToListAsync(ct);
            string[] missing = [.. wanted.Except(has)];
            if (missing.Length > 0)
            {
                await RoleClaimSeeder.SeedRoleAsync(db, roleManager, missing, role.Key.RoleName, registry, ct);
                roleGrants += missing.Length;
            }
        }

        // User claims.
        int userClaimGrants = 0;
        var userHolds = await db.UserClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && oldNames.Contains(c.ClaimValue!))
            .Select(c => new { c.UserId, c.ClaimValue }).ToListAsync(ct);
        foreach (var user in userHolds.GroupBy(u => u.UserId))
        {
            string[] wanted = [.. InventorySimplifyMap.Where(m => user.Any(h => h.ClaimValue == m.Old)).Select(m => m.New).Distinct()];
            List<string> has = await db.UserClaims
                .Where(c => c.UserId == user.Key && c.ClaimType == PermissionClaim.Type && wanted.Contains(c.ClaimValue!))
                .Select(c => c.ClaimValue!).ToListAsync(ct);
            foreach (string grant in wanted.Except(has))
            {
                db.UserClaims.Add(new IdentityUserClaim<Guid> { UserId = user.Key, ClaimType = PermissionClaim.Type, ClaimValue = grant });
                userClaimGrants++;
            }
        }

        // Live grant overrides (never a lapsed one, never a deny).
        int overrideGrants = 0;
        var overrides = await db.UserPermissionOverrides
            .Where(o => o.IsGranted && oldNames.Contains(o.Permission) && (o.ExpiresAt == null || o.ExpiresAt > now))
            .Select(o => new { o.UserId, o.Permission, o.GrantedById, o.ExpiresAt })
            .ToListAsync(ct);
        foreach (var user in overrides.GroupBy(o => o.UserId))
        {
            foreach (string grant in InventorySimplifyMap.Where(m => user.Any(o => o.Permission == m.Old)).Select(m => m.New).Distinct())
            {
                if (await db.UserPermissionOverrides.AnyAsync(o => o.UserId == user.Key && o.Permission == grant, ct))
                {
                    continue;
                }

                var source = user.First(o => InventorySimplifyMap.Any(m => m.Old == o.Permission && m.New == grant));
                db.UserPermissionOverrides.Add(UserPermissionOverride.Grant(
                    user.Key, grant, source.GrantedById, $"INV2: mapped from {source.Permission}", now, source.ExpiresAt).ValueOrThrow());
                overrideGrants++;
            }
        }

        await db.SaveChangesAsync(ct);
        return (roleGrants, userClaimGrants, overrideGrants);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Seed.InventorySimplifyGrantsV1: granted the stock entry/count permissions - role claims {RoleClaims}, user claims {UserClaims}, overrides {Overrides}.")]
    private static partial void LogInventorySimplifyGrants(ILogger logger, int roleClaims, int userClaims, int overrides);

    /// <summary>
    /// LR (plan §6): <c>Seed.LendingV1</c>, once, one transaction. Storekeeper gets Lending.View/Manage and
    /// Retirement.Request; InventoryManager gets all four (on a fresh database its dynamic V1 "every Inventory permission"
    /// filter already holds them - the grant is then a no-op, so dev and fresh converge). Admin holds every catalog
    /// permission through <c>RoleClaimSeeder</c>. A renamed or deleted role is skipped (the R1 guard).
    /// </summary>
    private static async Task GrantLendingOnceAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == LendingMarkerV1, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        if (await roleManager.FindByNameAsync(InventoryRoleNames.Storekeeper) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(
                db, roleManager, ["Inventory.Lending.View", "Inventory.Lending.Manage", "Inventory.Retirement.Request"],
                InventoryRoleNames.Storekeeper, registry, ct);
        }

        if (await roleManager.FindByNameAsync(InventoryRoleNames.InventoryManager) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(
                db, roleManager,
                ["Inventory.Lending.View", "Inventory.Lending.Manage", "Inventory.Retirement.Request"],
                InventoryRoleNames.InventoryManager, registry, ct);
        }

        db.Settings.Add(Setting.Seed(
            LendingMarkerV1,
            timeProvider.GetUtcNow().ToString("O"),
            MarkerCategory,
            "LR: present means Storekeeper (Lending.View/Manage, Retirement.Request) and InventoryManager (all four) were granted once.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("LR: lending permissions granted to Storekeeper and InventoryManager once");
    }

    private static async Task SeedRolesOnceAsync(HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, CancellationToken ct)
    {
        if (!await roleManager.RoleExistsAsync(InventoryRoleNames.Storekeeper))
        {
            IdentityResult created = await roleManager.CreateAsync(AppRole.CreateCustom(
                InventoryRoleNames.Storekeeper, "استلام وتوزيع ونقل وإرجاع المخزون - بدون تسويات أو بيانات أساسية", "أمين المخزن").ValueOrThrow());
            ThrowIfFailed(created, InventoryRoleNames.Storekeeper);

            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, StorekeeperPermissions(), InventoryRoleNames.Storekeeper, registry, ct);
        }

        if (!await roleManager.RoleExistsAsync(InventoryRoleNames.InventoryManager))
        {
            IdentityResult created = await roleManager.CreateAsync(AppRole.CreateCustom(
                InventoryRoleNames.InventoryManager, "كل صلاحيات المخزون فيما عدا تعيين أمناء المخازن", "مدير المخزون").ValueOrThrow());
            ThrowIfFailed(created, InventoryRoleNames.InventoryManager);

            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, InventoryManagerPermissions(registry), InventoryRoleNames.InventoryManager, registry, ct);
        }
    }

    /// <summary>INV-FIX-7/R5: <c>roleManager.CreateAsync</c>'s <see cref="IdentityResult"/> was
    /// previously discarded - a failed create (e.g. a name collision) silently fell through to
    /// <see cref="RoleClaimSeeder.SeedRoleAsync"/> seeding claims for a role that doesn't
    /// exist.</summary>
    private static void ThrowIfFailed(IdentityResult result, string roleName)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to create role '{roleName}': {string.Join("; ", result.Errors.Select(e => e.Description))}");
        }
    }

    private static async Task GrantOperateAllToExistingInventoryManagerAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, CancellationToken ct)
    {
        AppRole? role = await roleManager.FindByNameAsync(InventoryRoleNames.InventoryManager);
        if (role is null)
        {
            // Either V1 just created it above (already with OperateAll, since it's included in
            // InventoryManagerPermissions()), or the role never existed at all - nothing to fix.
            return;
        }

        bool heldViewAllWarehouses = await db.RoleClaims.AnyAsync(
            rc => rc.RoleId == role.Id && rc.ClaimType == PermissionClaim.Type && rc.ClaimValue == "Inventory.Stock.ViewAllWarehouses", ct);
        if (!heldViewAllWarehouses)
        {
            return;
        }

        // KL-A6: OperateAll is no longer in the registry (SeedRoleAsync would throw); every database that needed this grant
        // ran it before KL-A6, and Seed.WarehouseKeepersCleanupV1 removes the name again.
        _ = registry;
    }

    /// <summary>K0/R1 (owner review): guarded exactly like <see cref="GrantOperateAllToExistingInventoryManagerAsync"/>
    /// - <c>FindByNameAsync</c> per role, skip (never throw) if a role was renamed or deleted,
    /// rather than calling <see cref="RoleClaimSeeder.SeedRoleAsync"/> blindly (which throws when
    /// the role doesn't exist). Idempotent per-permission (<see cref="RoleClaimSeeder.SeedRoleAsync"/>'s
    /// own "add what's missing" diff), so granting a permission V1 may have already added on a
    /// fresh database (InventoryManager's own dynamic <c>Module == "Inventory"</c> filter already
    /// picks up the new <c>Inventory.KitchenIssues.*</c>/<c>Inventory.KitchenReturns.*</c>
    /// permissions there) is harmless - this method's real job is the EXISTING dev database, where
    /// InventoryManager was created long before Kitchen existed and V1's own "role already exists"
    /// branch never re-ran.</summary>
    private static async Task GrantKitchenPermissionsToExistingRolesAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, CancellationToken ct)
    {
        if (await roleManager.FindByNameAsync(InventoryRoleNames.Storekeeper) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, StorekeeperKitchenPermissions(), InventoryRoleNames.Storekeeper, registry, ct);
        }

        if (await roleManager.FindByNameAsync(InventoryRoleNames.InventoryManager) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, InventoryManagerKitchenPermissions(), InventoryRoleNames.InventoryManager, registry, ct);
        }
    }

    /// <summary>D-KIT-13: Storekeeper gets the read/create/confirm slice of issuing, the receive slice of returns, and the
    /// ability to pick a kitchen when issuing. INV2-S6 (review P-3, accepted P6 widening): the old "never Cancel a kitchen
    /// issue" no longer holds - one <c>StockEntries.Cancel</c> covers every purpose, and the Storekeeper's V1 list already
    /// maps its receipt/distribution/transfer/return Cancel to it.
    /// 6 bare strings - the same deliberate exception <see cref="StorekeeperPermissions"/> already
    /// documents.</summary>
    private static IEnumerable<string> StorekeeperKitchenPermissions() =>
    [
        // INV2-S6: KitchenIssues.View/Create/Confirm and KitchenReturns.View/Receive, mapped (InventorySimplifyMap).
        "Inventory.StockEntries.View",
        "Inventory.StockEntries.Create",
        "Inventory.StockEntries.Submit",
        "Inventory.StockEntries.Receive",
    ];

    /// <summary>D-KIT-13: every <c>KitchenIssues</c>/<c>KitchenReturns</c> permission (org-wide,
    /// matching InventoryManager's own "everything except AssignKeeper" shape), plus the two
    /// Kitchen-module permissions D-KIT-13 names for this role (KPC removed MaterialRequests.Reject) - reading a material
    /// request stays an Inventory-staff action (K0 disagreement 7), never kitchen-scoped.</summary>
    private static IEnumerable<string> InventoryManagerKitchenPermissions() =>
    [
        // INV2-S6: KitchenIssues.* and KitchenReturns.*, mapped (InventorySimplifyMap).
        "Inventory.StockEntries.View",
        "Inventory.StockEntries.Create",
        "Inventory.StockEntries.Submit",
        "Inventory.StockEntries.Cancel",
        "Inventory.StockEntries.Receive",
        "Kitchen.MaterialRequests.View",
    ];

    /// <summary>
    /// BS-A1: <c>Seed.NeedsCleanupV1</c>. The Needs feature is removed (owner-approved), and with it the five
    /// <c>Inventory.Needs.*</c> permissions and <c>Inventory.Distributions.OverrideEntitlement</c>. The registry is in-memory
    /// and <see cref="RoleClaimSeeder"/> only adds, so the names would stay behind in every table that stores a permission
    /// name - and <c>SetRolePermissions</c> rejects a role whose current list carries an unknown name. Deletes them, once,
    /// from role claims (every role), user claims and user permission overrides - the FIX-5 <c>Seed.CostingCleanupV1</c>
    /// shape - and logs the count per table, also kept in the marker's description.
    /// </summary>
    private static async Task CleanupNeedsPermissionsAsync(HrDbContext db, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == NeedsCleanupMarkerV1, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        int roleClaims = await db.RoleClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedNeedsPermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int userClaims = await db.UserClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedNeedsPermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int overrides = await db.UserPermissionOverrides.Where(o => RemovedNeedsPermissions.Contains(o.Permission)).ExecuteDeleteAsync(ct);

        db.Settings.Add(Setting.Seed(
            NeedsCleanupMarkerV1, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            $"BS-A1: removed Inventory.Needs.* and Inventory.Distributions.OverrideEntitlement - role claims {roleClaims}, " +
            $"user claims {userClaims}, user permission overrides {overrides}.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogNeedsCleanup(logger, roleClaims, userClaims, overrides);
    }

    /// <summary>
    /// INV3 P6: <c>Seed.Inv3BatchesCleanupV1</c> - <c>Inventory.Batches.View</c> / <c>.OverrideAllocation</c> are obsolete
    /// (V3 has no batches). Deleted once from role claims, user claims and user permission overrides (the
    /// <c>Seed.NeedsCleanupV1</c> shape), counts logged and kept in the marker.
    /// </summary>
    private static async Task CleanupInv3BatchPermissionsAsync(HrDbContext db, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == Inv3BatchesCleanupMarkerV1, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        int roleClaims = await db.RoleClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedBatchPermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int userClaims = await db.UserClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedBatchPermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int overrides = await db.UserPermissionOverrides.Where(o => RemovedBatchPermissions.Contains(o.Permission)).ExecuteDeleteAsync(ct);

        db.Settings.Add(Setting.Seed(
            Inv3BatchesCleanupMarkerV1, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            $"INV3 P6: removed Inventory.Batches.* - role claims {roleClaims}, user claims {userClaims}, user permission overrides {overrides}.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogBatchesCleanup(logger, roleClaims, userClaims, overrides);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Seed.Inv3BatchesCleanupV1: removed Inventory.Batches.* - role claims {RoleClaims}, user claims {UserClaims}, overrides {Overrides}.")]
    private static partial void LogBatchesCleanup(ILogger logger, int roleClaims, int userClaims, int overrides);

    /// <summary>
    /// BS-A3: <c>Seed.BeneficiaryAttachmentsV1</c>. Every role holding <c>Inventory.Beneficiaries.View</c> gets
    /// <c>Inventory.Beneficiaries.Attachments.View</c>, and every role holding <c>.Update</c> gets <c>.Attachments.Manage</c> -
    /// once, by what each role holds at that moment (a role's later edits are the admin's own). On a fresh database the
    /// InventoryManager V1 "all Inventory" filter already includes both (the step adds nothing there); the dev database's
    /// roles are older than the permissions. Bare strings, like the other steps here (Hr has no reference to
    /// Beneficiaries.Contracts).
    /// </summary>
    private static async Task GrantBeneficiaryAttachmentsAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == BeneficiaryAttachmentsMarkerV1, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        (string Holds, string Grant)[] pairs =
        [
            ("Inventory.Beneficiaries.View", "Inventory.Beneficiaries.Attachments.View"),
            ("Inventory.Beneficiaries.Update", "Inventory.Beneficiaries.Attachments.Manage"),
        ];

        int granted = 0;
        foreach ((string holds, string grant) in pairs)
        {
            List<string> roleNames = await db.RoleClaims
                .Where(c => c.ClaimType == PermissionClaim.Type && c.ClaimValue == holds)
                .Join(db.Roles, c => c.RoleId, r => r.Id, (c, r) => r.Name!)
                .Distinct()
                .OrderBy(n => n)
                .ToListAsync(ct);

            foreach (string roleName in roleNames)
            {
                Guid roleId = (await roleManager.FindByNameAsync(roleName))!.Id;
                if (!await db.RoleClaims.AnyAsync(c => c.RoleId == roleId && c.ClaimType == PermissionClaim.Type && c.ClaimValue == grant, ct))
                {
                    await RoleClaimSeeder.SeedRoleAsync(db, roleManager, [grant], roleName, registry, ct);
                    granted++;
                }
            }
        }

        db.Settings.Add(Setting.Seed(
            BeneficiaryAttachmentsMarkerV1, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            $"BS-A3: granted the beneficiary attachment permissions to the roles holding Beneficiaries.View/.Update - {granted} grant(s).").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogBeneficiaryAttachments(logger, granted);
    }

    /// <summary>A permission the owner keeps Admin only (BS-A4 <c>Seed.BeneficiaryDeleteV1</c>, NWF <c>Seed.NeedDeleteV1</c>).</summary>
    private sealed record AdminOnlyStep(string Marker, string Permission, string Note);

    /// <summary>
    /// BS-A4 / NWF: InventoryManager's V1 list is "every Inventory-module permission", so on a fresh database V1 grants an
    /// Admin-only permission too. This step removes it from InventoryManager, once - a dev database's InventoryManager never had
    /// it (V1 ran before it existed), so there it removes nothing. Admin keeps it through <see cref="RoleClaimSeeder"/>.
    /// Marker-gated like the other steps, so a later deliberate grant by an administrator is never undone.
    /// </summary>
    private static async Task KeepAdminOnlyOnceAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, TimeProvider timeProvider, ILogger logger, AdminOnlyStep step, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == step.Marker, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        int removed = 0;
        if (await roleManager.FindByNameAsync(InventoryRoleNames.InventoryManager) is AppRole manager)
        {
            removed = await db.RoleClaims
                .Where(c => c.RoleId == manager.Id && c.ClaimType == PermissionClaim.Type && c.ClaimValue == step.Permission)
                .ExecuteDeleteAsync(ct);
        }

        db.Settings.Add(Setting.Seed(
            step.Marker, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            $"{step.Note} - removed from InventoryManager: {removed}.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogAdminOnly(logger, step.Marker, removed);
    }

    /// <summary>
    /// FAM-A2 (plan §6): <c>Seed.FamiliesV1</c>. Every role holding <c>Inventory.Beneficiaries.Update</c> gets
    /// <c>Inventory.Beneficiaries.Members.Health</c> and <c>Inventory.Beneficiaries.Restructure</c> - once, by what each
    /// role holds at that moment (the <see cref="GrantBeneficiaryAttachmentsAsync"/> shape). On a fresh database the
    /// InventoryManager V1 "all Inventory" filter already includes both; Admin gets them through
    /// <see cref="RoleClaimSeeder"/>'s <c>registry.All</c>. Bare strings, like the other steps here.
    /// </summary>
    private static async Task GrantFamiliesAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == FamiliesMarkerV1, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        string[] grants = ["Inventory.Beneficiaries.Members.Health", "Inventory.Beneficiaries.Restructure"];
        List<string> roleNames = await db.RoleClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && c.ClaimValue == "Inventory.Beneficiaries.Update")
            .Join(db.Roles, c => c.RoleId, r => r.Id, (c, r) => r.Name!)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(ct);

        int granted = 0;
        foreach (string roleName in roleNames)
        {
            Guid roleId = (await roleManager.FindByNameAsync(roleName))!.Id;
            List<string> missing = [];
            foreach (string grant in grants)
            {
                if (!await db.RoleClaims.AnyAsync(c => c.RoleId == roleId && c.ClaimType == PermissionClaim.Type && c.ClaimValue == grant, ct))
                {
                    missing.Add(grant);
                }
            }

            if (missing.Count > 0)
            {
                await RoleClaimSeeder.SeedRoleAsync(db, roleManager, missing, roleName, registry, ct);
                granted += missing.Count;
            }
        }

        db.Settings.Add(Setting.Seed(
            FamiliesMarkerV1, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            $"FAM-A2: granted Members.Health and Restructure to the roles holding Beneficiaries.Update - {granted} grant(s).").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogFamilies(logger, granted);
    }

    /// <summary>FC A4: the <see cref="GrantFamiliesAsync"/> shape for any later one-time grant - every role holding
    /// <c>Inventory.Beneficiaries.Update</c> at that moment gets <paramref name="grants"/>, once (the marker). A fresh
    /// database's InventoryManager V1 filter and Admin's registry list already include them.</summary>
    private static Task GrantToUpdateHoldersOnceAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, ILogger logger,
        string marker, string[] grants, string description, CancellationToken ct) =>
        GrantToHoldersOnceAsync(db, roleManager, registry, timeProvider, logger, marker, "Inventory.Beneficiaries.Update", grants, description, ct);

    /// <summary>INV3 P2: the same one-time grant, keyed on any holder permission.</summary>
    private static async Task GrantToHoldersOnceAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, ILogger logger,
        string marker, string holderPermission, string[] grants, string description, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == marker, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        List<string> roleNames = await db.RoleClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && c.ClaimValue == holderPermission)
            .Join(db.Roles, c => c.RoleId, r => r.Id, (c, r) => r.Name!)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(ct);

        int granted = 0;
        foreach (string roleName in roleNames)
        {
            Guid roleId = (await roleManager.FindByNameAsync(roleName))!.Id;
            List<string> missing = [];
            foreach (string grant in grants)
            {
                if (!await db.RoleClaims.AnyAsync(c => c.RoleId == roleId && c.ClaimType == PermissionClaim.Type && c.ClaimValue == grant, ct))
                {
                    missing.Add(grant);
                }
            }

            if (missing.Count > 0)
            {
                await RoleClaimSeeder.SeedRoleAsync(db, roleManager, missing, roleName, registry, ct);
                granted += missing.Count;
            }
        }

        db.Settings.Add(Setting.Seed(marker, timeProvider.GetUtcNow().ToString("O"), MarkerCategory, $"{description} - {granted} grant(s).").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogOnceGrant(logger, marker, granted);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Marker}: {Granted} role grant(s).")]
    private static partial void LogOnceGrant(ILogger logger, string marker, int granted);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seed.FamiliesV1: {Granted} role grant(s).")]
    private static partial void LogFamilies(ILogger logger, int granted);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Marker}: removed from InventoryManager: {Removed}.")]
    private static partial void LogAdminOnly(ILogger logger, string marker, int removed);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seed.BeneficiaryAttachmentsV1: {Granted} role grant(s).")]
    private static partial void LogBeneficiaryAttachments(ILogger logger, int granted);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Seed.NeedsCleanupV1: removed the Needs permissions - role claims {RoleClaims}, user claims {UserClaims}, overrides {Overrides}.")]
    private static partial void LogNeedsCleanup(ILogger logger, int roleClaims, int userClaims, int overrides);

    /// <summary>FR-PER-INV-003: "receive, distribute, transfer, return, view; no adjustments, no
    /// master data." Bare permission strings, not symbols - the one deliberate exception to this
    /// codebase's own "never a bare string" convention: <c>Hr.Infrastructure</c> cannot reference
    /// <c>Inventory.Contracts</c> (FR-INT-INV-001's boundary runs both ways in practice, even
    /// though only Inventory's own side is named there), so <c>InventoryPermissions</c>' symbols
    /// are not reachable from here. <see cref="RoleClaimSeeder.SeedRoleAsync"/>'s own
    /// <c>registry.Exists</c> check is what catches a typo here, since nothing else can. No
    /// <c>Adjustments.*</c> and no create/update on any master-data entity (Products, Categories,
    /// Units, Warehouses, Suppliers, SupplierProducts) - view-only there, matching "no master
    /// data" - and no <c>OverrideAllocation</c>/<c>ViewAllWarehouses</c>/
    /// <c>OperateAll</c>, each its own manager-level escalation.</summary>
    private static IEnumerable<string> StorekeeperPermissions() =>
    [
        "Inventory.Beneficiaries.View",
        "Inventory.Products.View",
        "Inventory.Categories.View",
        "Inventory.Units.View",
        "Inventory.Warehouses.View",
        "Inventory.Suppliers.View",
        "Inventory.SupplierProducts.View",
        // INV2-S6: the old document permissions (Receipts/Distributions/Transfers/Returns.*) are gone - a fresh database gets
        // the stock-entry permissions they map to (InventorySimplifyMap). An existing one ran this list before (marker).
        "Inventory.StockEntries.View",
        "Inventory.StockEntries.Create",
        "Inventory.StockEntries.Submit",
        "Inventory.StockEntries.Receive",
        "Inventory.StockEntries.Cancel",
        "Inventory.StockEntries.Attach",
        "Inventory.Stock.View",
        "Inventory.Transactions.View", // INV3 P6: Inventory.Batches.View dropped (obsolete, no batches in V3)
    ];

    /// <summary>Every Inventory permission except <c>Warehouses.AssignKeeper</c> (the grant that
    /// itself controls warehouse visibility) - includes <c>Warehouses.OperateAll</c> now that it
    /// exists (INV-FIX-1/H2/D2), since InventoryManager is exactly the org-wide role D2's
    /// cross-warehouse write grant is for.</summary>
    private static IEnumerable<string> InventoryManagerPermissions(IPermissionRegistry registry) =>
        registry.All
            .Where(p => p.Module == "Inventory" && p.Permission != "Inventory.Warehouses.AssignKeeper")
            .Select(p => p.Permission);
}
