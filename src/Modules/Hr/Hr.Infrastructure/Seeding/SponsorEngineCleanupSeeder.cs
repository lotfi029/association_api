using BuildingBlocks;
using BuildingBlocks.Persistence;
using Hr.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// SPN (2026-12): <c>Seed.SponsorEngineCleanupV1</c>. The old Finance sponsorships and SE programs left the
/// app for the sponsorship engine in Beneficiaries; their 8 permissions are gone from the registry,
/// but <see cref="RoleClaimSeeder"/> only ever adds - so the names would stay in every table that
/// stores a permission name, and <c>SetRolePermissions</c> rejects a role whose current list
/// carries an unknown name. Deletes them, once, from role claims (every role, custom ones
/// included), user claims and user permission overrides - the FIX-5 pattern
/// (<see cref="KitchenRoleSeeder"/>'s <c>Seed.CostingCleanupV1</c>). The names are literal strings
/// on purpose: the constants no longer exist. Logs the count per table and keeps it in the
/// marker's description. A JWT already issued keeps the claim until it expires - harmless, no
/// route checks it any more.
/// </summary>
internal static partial class SponsorEngineCleanupSeeder
{
    private const string Marker = "Seed.SponsorEngineCleanupV1";
    private const string MarkerCategory = "Seed";

    private static readonly string[] RemovedPermissions =
    [
        "Finance.Sponsorships.View", "Finance.Sponsorships.Manage", "Finance.Sponsorships.RecordPayment",
        "Finance.Programs.View", "Finance.Programs.Manage", "Finance.Programs.Enroll", "Finance.Programs.Orders",
        "Finance.Programs.Approve",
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
            $"SPN: removed the 8 Finance.Sponsorships.* and Finance.Programs.* permissions - role claims {roleClaims}, " +
            $"user claims {userClaims}, user permission overrides {overrides}.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogCleanup(logger, roleClaims, userClaims, overrides);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Seed.SponsorEngineCleanupV1: removed the 8 old sponsorship and program permissions - role claims {RoleClaims}, user claims {UserClaims}, user permission overrides {Overrides}.")]
    private static partial void LogCleanup(ILogger logger, int roleClaims, int userClaims, int overrides);
}
