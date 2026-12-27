using BuildingBlocks.Access;
using BuildingBlocks.Persistence;
using Hr.Contracts;
using Hr.Domain;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// Finance F1 (D-FIN-24). Seeds Accountant «محاسب» and FinanceManager «مدير مالي» and their default claims exactly once,
/// ever - the <see cref="KitchenRoleSeeder"/> V1 shape (marker <c>Seed.FinanceRolesV1</c>), not
/// <see cref="RoleClaimSeeder"/>'s per-boot reassert. A revoked claim, a deleted role or a renamed role stays that way
/// across every future restart. Admin gets the 23 Finance permissions through <see cref="RoleClaimSeeder"/>'s normal
/// <c>registry.All</c> path; no existing Kitchen or Inventory role gets any.
/// </summary>
internal static class FinanceRoleSeeder
{
    private const string SeedMarkerV1 = "Seed.FinanceRolesV1";
    private const string SeedMarkerV2 = "Seed.FinanceRolesV2";
    private const string SeedMarkerV3 = "Seed.FinanceRolesV3";
    private const string SeedMarkerV4 = "Seed.FinanceRolesV4";
    private const string SeedMarkerV5 = "Seed.FinanceRolesV5";
    private const string SeedMarkerV6 = "Seed.FinanceRolesV6";
    private const string SeedMarkerV7 = "Seed.FinanceRolesV7";
    private const string SeedMarkerV8 = "Seed.FinanceRolesV8";
    private const string MarkerCategory = "Seed";

    public static async Task SeedAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, CancellationToken ct)
    {
        await SeedV1Async(db, roleManager, registry, timeProvider, ct);
        await SeedV2Async(db, roleManager, registry, timeProvider, ct);
        await SeedV3Async(db, roleManager, registry, timeProvider, ct);
        await SeedV4Async(db, roleManager, registry, timeProvider, ct);
        await SeedV5Async(db, roleManager, registry, timeProvider, ct);
        await SeedV6Async(db, timeProvider, ct);
        await SeedV7Async(db, roleManager, registry, timeProvider, ct);
        await SeedV8Async(db, roleManager, registry, timeProvider, ct);
    }

    /// <summary>
    /// PTY (sponsor and family accounts), marker <c>Seed.FinanceRolesV7</c>, once: FinanceManager gets
    /// <c>Finance.PartyAccounts.Move</c> and <c>Beneficiaries.SponsorOrders.ChargeAssociation</c> (both dangerous; Admin gets
    /// them through the registry). A renamed or deleted role is skipped. (V6 was already taken by KD-3, so the party grants
    /// are V7.)
    /// </summary>
    private static async Task SeedV7Async(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == SeedMarkerV7, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        if (await roleManager.FindByNameAsync(FinanceRoleNames.FinanceManager) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(
                db, roleManager,
                ["Finance.PartyAccounts.Move", "Beneficiaries.SponsorOrders.ChargeAssociation"],
                FinanceRoleNames.FinanceManager, registry, ct);
        }

        db.Settings.Add(Setting.Seed(
            SeedMarkerV7, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            "PTY: present means FinanceManager was granted the party-account move and the association charge once.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// KD-3 (the kitchen purchase order's two approvals), marker <c>Seed.FinanceRolesV6</c>, once: FinanceManager gets
    /// <c>Inventory.PurchaseOrders.FinanceApprove</c> (sends a kitchen-approved order). A renamed or deleted role is skipped.
    /// </summary>
    private static async Task SeedV6Async(HrDbContext db, TimeProvider timeProvider, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == SeedMarkerV6, ct))
        {
            return;
        }

        // APPROVALS-REMOVED: the FinanceApprove permission no longer exists, so this step only writes its marker on a fresh
        // database (the name was removed from existing ones by ApprovalsCleanupSeeder).
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        db.Settings.Add(Setting.Seed(
            SeedMarkerV6, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            "KD-3: present means FinanceManager was granted the kitchen purchase order finance approval once.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// SPN (the sponsorship engine in Beneficiaries), marker <c>Seed.FinanceRolesV5</c>, once: FinanceManager views the
    /// sponsorships, approves sponsor payments and disbursement orders (maker-checker) and exports; Accountant views and
    /// records payments. A renamed or deleted role is skipped.
    /// </summary>
    private static async Task SeedV5Async(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == SeedMarkerV5, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        if (await roleManager.FindByNameAsync(FinanceRoleNames.FinanceManager) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(
                db, roleManager,
                ["Beneficiaries.Sponsorships.View", "Beneficiaries.Sponsorships.Export"],
                FinanceRoleNames.FinanceManager, registry, ct);
        }

        if (await roleManager.FindByNameAsync(FinanceRoleNames.Accountant) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(
                db, roleManager, ["Beneficiaries.Sponsorships.View", "Beneficiaries.SponsorPayments.Record"],
                FinanceRoleNames.Accountant, registry, ct);
        }

        db.Settings.Add(Setting.Seed(
            SeedMarkerV5, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            "SPN: present means the Finance roles were granted the sponsorship engine permissions once.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// SE-1 (sponsor engine), marker <c>Seed.FinanceRolesV4</c>, once: FinanceManager gets the five Finance.Programs.*
    /// permissions; Accountant gets View, Enroll and Orders (he prepares, the manager approves - maker-checker). On a fresh
    /// database V1's registry filter already gave FinanceManager all five, so V4 adds nothing to it there. A renamed or
    /// deleted role is skipped.
    /// </summary>
    private static async Task SeedV4Async(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == SeedMarkerV4, ct))
        {
            return;
        }

        // SPN: Finance.Programs.* left the catalog with the old programs; the step only writes its marker now (a
        // fresh database never needs it, an existing one already ran it and SponsorEngineCleanupSeeder removed the names).
        _ = roleManager;
        _ = registry;
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        db.Settings.Add(Setting.Seed(
            SeedMarkerV4, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            "SE-1: present means the Finance roles were granted Finance.Programs.* once.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// KX (FR-017.7, X-D4/X-D17, review C2): marker <c>Seed.FinanceRolesV3</c>, once: FinanceManager approves extra
    /// materials above the kitchen manager's limit - <c>Kitchen.Extras.View</c> + <c>Kitchen.Extras.Approve</c>. KL (2026-12-05):
    /// extras need no approval, so only <c>View</c> is granted now (<c>Seed.ExtrasApproveCleanupV1</c> removed Approve). Here and
    /// not in <c>KitchenRoleSeeder</c> V5: that seeder runs first (<c>HrModule</c>), before this one has created the role on
    /// a fresh database. A renamed or deleted FinanceManager is skipped. Bare strings - the documented exception
    /// (<c>Hr.Infrastructure</c> cannot reference <c>Kitchen.Contracts</c>); <c>registry.Exists</c> catches a typo.
    /// </summary>
    private static async Task SeedV3Async(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == SeedMarkerV3, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        if (await roleManager.FindByNameAsync(FinanceRoleNames.FinanceManager) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(
                db, roleManager, ["Kitchen.Extras.View"], FinanceRoleNames.FinanceManager, registry, ct);
        }

        db.Settings.Add(Setting.Seed(
            SeedMarkerV3, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            "KX: present means FinanceManager was granted Kitchen.Extras.View/Approve once.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Rev. 2 (D-R2-17), marker <c>Seed.FinanceRolesV2</c>, once: FinanceManager gets the 16 new permissions, Accountant
    /// gets 8 (Loans View/Manage/Collect, Entries View/Create, Assets View/Manage, Payroll View), and the new LoansOfficer
    /// «مسؤول القروض» is created with Loans View/Manage/Collect. A renamed or deleted FinanceManager/Accountant is skipped,
    /// never thrown on (the KitchenRoleSeeder R1 guard); an existing LoansOfficer is left as it is. On a fresh database
    /// V1 already gave FinanceManager all 39 (its registry filter), so V2 adds nothing to it there - dev and fresh converge.
    /// </summary>
    private static async Task SeedV2Async(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == SeedMarkerV2, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

        if (await roleManager.FindByNameAsync(FinanceRoleNames.FinanceManager) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, RevisionTwoPermissions(), FinanceRoleNames.FinanceManager, registry, ct);
        }

        if (await roleManager.FindByNameAsync(FinanceRoleNames.Accountant) is not null)
        {
            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, AccountantRevisionTwoPermissions(), FinanceRoleNames.Accountant, registry, ct);
        }

        if (!await roleManager.RoleExistsAsync(FinanceRoleNames.LoansOfficer))
        {
            IdentityResult created = await roleManager.CreateAsync(AppRole.CreateCustom(
                FinanceRoleNames.LoansOfficer, "تسجيل القروض الحسنة والمستفيدين وتحصيل الأقساط - بدون اعتماد", "مسؤول القروض").ValueOrThrow());
            ThrowIfFailed(created, FinanceRoleNames.LoansOfficer);

            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, LoansOfficerPermissions(), FinanceRoleNames.LoansOfficer, registry, ct);
        }

        db.Settings.Add(Setting.Seed(
            SeedMarkerV2,
            timeProvider.GetUtcNow().ToString("O"),
            MarkerCategory,
            "Finance rev. 2: present means FinanceManager (+16), Accountant (+8) and LoansOfficer (3) were seeded once. " +
            "Never re-read - a revoked claim, a deleted role or a renamed role stays that way.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static async Task SeedV1Async(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == SeedMarkerV1, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

        if (!await roleManager.RoleExistsAsync(FinanceRoleNames.FinanceManager))
        {
            IdentityResult created = await roleManager.CreateAsync(AppRole.CreateCustom(
                FinanceRoleNames.FinanceManager, "كل صلاحيات المالية بما فيها الاعتماد وإدارة الحسابات والصناديق", "مدير مالي").ValueOrThrow());
            ThrowIfFailed(created, FinanceRoleNames.FinanceManager);

            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, FinanceManagerPermissions(registry), FinanceRoleNames.FinanceManager, registry, ct);
        }

        if (!await roleManager.RoleExistsAsync(FinanceRoleNames.Accountant))
        {
            IdentityResult created = await roleManager.CreateAsync(AppRole.CreateCustom(
                FinanceRoleNames.Accountant, "تسجيل الإيرادات والمصروفات والتحويلات والكفالات وإعداد التسويات - بدون اعتماد", "محاسب").ValueOrThrow());
            ThrowIfFailed(created, FinanceRoleNames.Accountant);

            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, AccountantPermissions(), FinanceRoleNames.Accountant, registry, ct);
        }

        db.Settings.Add(Setting.Seed(
            SeedMarkerV1,
            timeProvider.GetUtcNow().ToString("O"),
            MarkerCategory,
            "Finance F1: present means Accountant/FinanceManager and their default claims were seeded once. Never re-read " +
            "after this - a revoked claim, a deleted role, or a renamed role all stay that way across every future restart.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Needs journey (owner, 2026-12-22), marker <c>Seed.FinanceRolesV8</c>, once: FinanceManager and Accountant read money
    /// needs, so they can execute them without opening the families. A renamed or deleted role is skipped.
    /// </summary>
    private static async Task SeedV8Async(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == SeedMarkerV8, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        foreach (string role in new[] { FinanceRoleNames.FinanceManager, FinanceRoleNames.Accountant })
        {
            if (await roleManager.FindByNameAsync(role) is not null)
            {
                await RoleClaimSeeder.SeedRoleAsync(db, roleManager, ["Beneficiaries.Needs.ViewMoney"], role, registry, ct);
            }
        }

        db.Settings.Add(Setting.Seed(
            SeedMarkerV8, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            "Needs: present means FinanceManager and Accountant were granted the money needs once.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static void ThrowIfFailed(IdentityResult result, string roleName)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to create role '{roleName}': {string.Join("; ", result.Errors.Select(e => e.Description))}");
        }
    }

    /// <summary>Plan §4: every Finance permission - 23 at F1, 39 since rev. 2 (a fresh database gets all 39 here).</summary>
    private static IEnumerable<string> FinanceManagerPermissions(IPermissionRegistry registry) =>
        registry.All.Where(p => p.Module == "Finance" && p.Permission != AdminOnlyPermission).Select(p => p.Permission);

    /// <summary>association_docs#213: which funds may go below zero is Admin's alone, on a new database as on an existing one.</summary>
    private const string AdminOnlyPermission = "Finance.Funds.AllowNegative";

    /// <summary>
    /// Plan §4: all 8 Views, plus <c>Funds.AllFunds</c>, <c>Transactions.Create/Submit/Cancel/Reverse</c>,
    /// <c>Reconciliation.Prepare</c> and <c>Reports.Export</c> = 14 (17 before SPN removed the three sponsorship names). Not the approve
    /// permissions, nor account, fund or category management. Bare strings - the same documented exception as
    /// <see cref="KitchenRoleSeeder"/>'s Cook list: <c>Hr.Infrastructure</c> cannot reference <c>Finance.Contracts</c>.
    /// <see cref="RoleClaimSeeder.SeedRoleAsync"/>'s <c>registry.Exists</c> check catches a typo.
    /// </summary>
    private static IEnumerable<string> AccountantPermissions() =>
    [
        "Finance.Funds.View",
        "Finance.Accounts.View",
        "Finance.Categories.View",
        "Finance.Transactions.View",
        "Finance.Reconciliation.View",
        "Finance.Reports.View",
        "Finance.Dashboard.View",
        "Finance.Funds.AllFunds",
        "Finance.Transactions.Create",
        "Finance.Transactions.Submit",
        "Finance.Transactions.Cancel",
        "Finance.Transactions.Reverse",
        "Finance.Reconciliation.Prepare",
        "Finance.Reports.Export",
    ];

    /// <summary>Rev. 2 §4: the 16 new permissions (FinanceManager's V2 grant). Bare strings, the same documented exception
    /// as <see cref="AccountantPermissions"/>. RAP (2026-12): the 6 Assets / Payroll names left the registry, so they leave
    /// this list too - it only runs on a fresh database (an existing one holds <c>Seed.FinanceRolesV2</c>, and
    /// <c>Seed.AssetsPayrollCleanupV1</c> removes the names there), and <see cref="RoleClaimSeeder.SeedRoleAsync"/> throws on
    /// a name the registry does not declare.</summary>
    private static IEnumerable<string> RevisionTwoPermissions() =>
    [
        "Finance.Loans.View",
        "Finance.Loans.Manage",
        "Finance.Loans.Collect",
        "Finance.Loans.WriteOff",
        "Finance.Loans.Setup",
        "Finance.Entries.View",
        "Finance.Entries.Create",
        "Finance.Entries.Free",
    ];

    /// <summary>Rev. 2 §4: Accountant 17 + 8 = 25. No approve, write-off, free entry, dispose, depreciate or post. RAP
    /// (2026-12): Assets View/Manage and Payroll View left with fixed assets and payroll (fresh databases only, as above).</summary>
    private static IEnumerable<string> AccountantRevisionTwoPermissions() =>
    [
        "Finance.Loans.View",
        "Finance.Loans.Manage",
        "Finance.Loans.Collect",
        "Finance.Entries.View",
        "Finance.Entries.Create",
    ];

    /// <summary>Rev. 2 (D-R2-17): «مسؤول القروض» - 3.</summary>
    private static IEnumerable<string> LoansOfficerPermissions() =>
    [
        "Finance.Loans.View",
        "Finance.Loans.Manage",
        "Finance.Loans.Collect",
    ];
}
