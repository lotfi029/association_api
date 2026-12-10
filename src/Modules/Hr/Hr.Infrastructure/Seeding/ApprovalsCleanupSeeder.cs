using BuildingBlocks;
using BuildingBlocks.Persistence;
using Hr.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// APPROVALS-REMOVED (2026-12-10): <c>Seed.ApprovalsCleanupV1</c>. The owner removed every approval step from the app -
/// whoever may do a thing finishes it in one action - so the 10 Approve permissions are gone from the registry. <see
/// cref="RoleClaimSeeder"/> only ever adds, so the names would stay in every table that stores a permission name, and
/// <c>SetRolePermissions</c> rejects a role whose current list carries an unknown name. Deletes them, once, from role claims
/// (every role, custom ones included), user claims and user permission overrides - the FIX-5 pattern. Runs after every role
/// seeder, so no earlier one-time step on an older database can put a removed name back. The names are literal strings on
/// purpose: the constants no longer exist.
/// </summary>
internal static partial class ApprovalsCleanupSeeder
{
    private const string Marker = "Seed.ApprovalsCleanupV1";
    private const string MarkerCategory = "Seed";

    private static readonly string[] RemovedPermissions =
    [
        "Finance.Transactions.Approve", "Finance.Entries.Approve", "Finance.Reconciliation.Approve", "Finance.Loans.Approve",
        "Inventory.PurchaseOrders.FinanceApprove", "Inventory.Adjustments.Approve", "Inventory.Retirement.Approve",
        "Beneficiaries.SponsorNeeds.Approve", "Beneficiaries.SponsorPayments.Approve", "Beneficiaries.SponsorOrders.Approve",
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
            $"APPROVALS-REMOVED: removed the 10 Approve permissions - role claims {roleClaims}, " +
            $"user claims {userClaims}, user permission overrides {overrides}.").ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogCleanup(logger, roleClaims, userClaims, overrides);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Seed.ApprovalsCleanupV1: removed the 10 Approve permissions - role claims {RoleClaims}, user claims {UserClaims}, user permission overrides {Overrides}.")]
    private static partial void LogCleanup(ILogger logger, int roleClaims, int userClaims, int overrides);
}
