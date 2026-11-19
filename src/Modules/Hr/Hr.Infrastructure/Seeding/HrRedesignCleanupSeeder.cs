using BuildingBlocks;
using BuildingBlocks.Persistence;
using Hr.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// HR-REDESIGN (2026-11): <c>Seed.HrRedesignCleanupV1</c>. The 16 permissions removed with the
/// leave feature, employee files and the password/access policy page are gone from the registry,
/// but <see cref="RoleClaimSeeder"/> only ever adds - so the names would stay in every table that
/// stores a permission name, and <c>SetRolePermissions</c> rejects a role whose current list
/// carries an unknown name. Deletes them, once, from role claims (every role, custom ones
/// included), user claims and user permission overrides - the FIX-5 pattern
/// (<see cref="KitchenRoleSeeder"/>'s <c>Seed.CostingCleanupV1</c>). The names are literal strings
/// on purpose: the constants no longer exist. Logs the count per table and keeps it in the
/// marker's description. A JWT already issued keeps the claim until it expires - harmless, no
/// route checks it any more.
/// </summary>
internal static partial class HrRedesignCleanupSeeder
{
    private const string Marker = "Seed.HrRedesignCleanupV1";
    private const string MarkerCategory = "Seed";

    private static readonly string[] RemovedPermissions =
    [
        "HR.Leaves.View", "HR.Leaves.ViewOwn", "HR.Leaves.Create", "HR.Leaves.Request",
        "HR.Leaves.Approve", "HR.Leaves.Reject", "HR.Leaves.Cancel", "HR.Leaves.SetEntitlement",
        "HR.Employees.UploadProfileImage", "HR.Employees.RemoveProfileImage",
        "HR.Employees.UploadContract", "HR.Employees.RemoveContract",
        "Identity.PasswordPolicy.View", "Identity.PasswordPolicy.Update",
        "Identity.AccessPolicy.View", "Identity.AccessPolicy.Update",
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
            $"HR-REDESIGN: removed 16 leave, employee-file and policy permissions - role claims {roleClaims}, " +
            $"user claims {userClaims}, user permission overrides {overrides}.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogCleanup(logger, roleClaims, userClaims, overrides);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Seed.HrRedesignCleanupV1: removed the 16 HR-redesign permissions - role claims {RoleClaims}, user claims {UserClaims}, user permission overrides {Overrides}.")]
    private static partial void LogCleanup(ILogger logger, int roleClaims, int userClaims, int overrides);
}
