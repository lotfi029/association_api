using BuildingBlocks.Access;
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
    private const string MarkerCategory = "Seed";

    public static async Task SeedAsync(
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
                FinanceRoleNames.FinanceManager, "كل صلاحيات المالية بما فيها الاعتماد وإدارة الحسابات والصناديق", "مدير مالي"));
            ThrowIfFailed(created, FinanceRoleNames.FinanceManager);

            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, FinanceManagerPermissions(registry), FinanceRoleNames.FinanceManager, registry, ct);
        }

        if (!await roleManager.RoleExistsAsync(FinanceRoleNames.Accountant))
        {
            IdentityResult created = await roleManager.CreateAsync(AppRole.CreateCustom(
                FinanceRoleNames.Accountant, "تسجيل الإيرادات والمصروفات والتحويلات والكفالات وإعداد التسويات - بدون اعتماد", "محاسب"));
            ThrowIfFailed(created, FinanceRoleNames.Accountant);

            await RoleClaimSeeder.SeedRoleAsync(db, roleManager, AccountantPermissions(), FinanceRoleNames.Accountant, registry, ct);
        }

        db.Settings.Add(Setting.Seed(
            SeedMarkerV1,
            timeProvider.GetUtcNow().ToString("O"),
            MarkerCategory,
            "Finance F1: present means Accountant/FinanceManager and their default claims were seeded once. Never re-read " +
            "after this - a revoked claim, a deleted role, or a renamed role all stay that way across every future restart."));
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

    /// <summary>Plan §4: every Finance permission - 23.</summary>
    private static IEnumerable<string> FinanceManagerPermissions(IPermissionRegistry registry) =>
        registry.All.Where(p => p.Module == "Finance").Select(p => p.Permission);

    /// <summary>
    /// Plan §4: all 8 Views, plus <c>Funds.AllFunds</c>, <c>Transactions.Create/Submit/Cancel/Reverse</c>,
    /// <c>Sponsorships.Manage/RecordPayment</c>, <c>Reconciliation.Prepare</c> and <c>Reports.Export</c> = 17. Not the approve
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
        "Finance.Sponsorships.View",
        "Finance.Reconciliation.View",
        "Finance.Reports.View",
        "Finance.Dashboard.View",
        "Finance.Funds.AllFunds",
        "Finance.Transactions.Create",
        "Finance.Transactions.Submit",
        "Finance.Transactions.Cancel",
        "Finance.Transactions.Reverse",
        "Finance.Sponsorships.Manage",
        "Finance.Sponsorships.RecordPayment",
        "Finance.Reconciliation.Prepare",
        "Finance.Reports.Export",
    ];
}
