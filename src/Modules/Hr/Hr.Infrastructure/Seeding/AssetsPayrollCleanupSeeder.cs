using BuildingBlocks;
using BuildingBlocks.Persistence;
using Hr.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// RAP (2026-12): <c>Seed.AssetsPayrollCleanupV1</c>. The owner removed Finance fixed assets «الأصول الثابتة» and payroll
/// posting «ترحيل الرواتب», so their 6 permissions are gone from the registry. <see cref="RoleClaimSeeder"/> only ever adds,
/// so the names would stay in every table that stores a permission name, and <c>SetRolePermissions</c> rejects a role whose
/// current list carries an unknown name. Deletes them, once, from role claims (every role, custom ones included), user
/// claims and user permission overrides - the FIX-5 pattern, a copy of <see cref="ApprovalsCleanupSeeder"/>. Runs after
/// every role seeder, so no earlier one-time step on an older database can put a removed name back. The names are literal
/// strings on purpose: the constants no longer exist.
/// </summary>
internal static partial class AssetsPayrollCleanupSeeder
{
    private const string Marker = "Seed.AssetsPayrollCleanupV1";
    private const string MarkerCategory = "Seed";

    private static readonly string[] RemovedPermissions =
    [
        "Finance.Assets.View", "Finance.Assets.Manage", "Finance.Assets.Dispose", "Finance.Assets.Depreciate",
        "Finance.Payroll.View", "Finance.Payroll.Post",
    ];

    public static async Task SeedAsync(HrDbContext db, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == Marker, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        int roleClaims = await db.RoleClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedPermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int userClaims = await db.UserClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && RemovedPermissions.Contains(c.ClaimValue!))
            .ExecuteDeleteAsync(ct);
        int overrides = await db.UserPermissionOverrides
            .Where(o => RemovedPermissions.Contains(o.Permission))
            .ExecuteDeleteAsync(ct);

        db.Settings.Add(Setting.Seed(
            Marker, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            $"RAP: removed the 6 fixed asset and payroll permissions - role claims {roleClaims}, " +
            $"user claims {userClaims}, user permission overrides {overrides}.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogCleanup(logger, roleClaims, userClaims, overrides);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Seed.AssetsPayrollCleanupV1: removed the 6 fixed asset and payroll permissions - role claims {RoleClaims}, user claims {UserClaims}, user permission overrides {Overrides}.")]
    private static partial void LogCleanup(ILogger logger, int roleClaims, int userClaims, int overrides);
}
