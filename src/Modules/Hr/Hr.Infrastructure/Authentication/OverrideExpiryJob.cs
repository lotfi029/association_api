using BuildingBlocks;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Hr.Infrastructure.Authentication;

/// <summary>
/// FIX-I2: every minute, the user permission overrides whose <see cref="UserPermissionOverride.ExpiresAt"/> has passed and
/// that no earlier run handled (<see cref="UserPermissionOverride.ExpirySwept"/> false - the column B2 kept for exactly this
/// sweep) are marked swept, and each affected employee's security stamp is bumped through
/// <see cref="UserManager{TUser}.UpdateSecurityStampAsync"/>, so a token minted while the override was live stops working at
/// its next validation instead of at its own expiry. The <c>LowStockJob</c> shape: a <see cref="BackgroundService"/> gated by
/// <see cref="BackgroundLoops.Enabled"/>, a one-minute <see cref="PeriodicTimer"/>, one scope per tick, a failed tick logged
/// and retried next minute.
/// <para><b>The audit row:</b> marking the override swept is an Update of an <c>IAuditable</c> entity, so the
/// <c>AuditSaveChangesInterceptor</c> writes one <c>shared.audit_logs</c> row per lapsed override (changed column
/// <c>ExpirySwept</c>, no actor - a periodic job), in the same transaction; the stamp change writes the employee's own row.</para>
/// <para><b>Correctness never depended on this job</b> (<see cref="UserPermissionOverride.IsExpired"/> is evaluated on read);
/// it only shortens the life of tokens issued before the lapse. A row re-activated by <c>ChangeGrant</c> clears the flag, so a
/// later lapse is swept again. <b>AMS0002:</b> nothing here reads a watched set - the overrides are read through their own
/// <c>DbSet</c> and each employee through <see cref="UserManager{TUser}.FindByIdAsync"/> - so no pragma is needed.</para>
/// </summary>
internal sealed class OverrideExpiryJob(
    IServiceScopeFactory scopeFactory, TimeProvider timeProvider, IConfiguration configuration, ILogger<OverrideExpiryJob> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(1);

    /// <summary>At most this many lapsed overrides per tick (the rest go next minute).</summary>
    private const int BatchSize = 500;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!BackgroundLoops.Enabled(configuration))
        {
            return;
        }

        using var timer = new PeriodicTimer(TickInterval);
        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Host shutting down - the loop condition ends the loop.
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Permission override expiry sweep failed");
            }
        }
    }

    /// <summary>One sweep; returns the number of employees whose stamp was bumped. Not private, so a Development trigger can
    /// drive it (the <c>RefreshTokenPruningService.PruneAsync</c> precedent).</summary>
    public async Task<int> SweepAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        HrDbContext db = scope.ServiceProvider.GetRequiredService<HrDbContext>();
        UserManager<Employee> users = scope.ServiceProvider.GetRequiredService<UserManager<Employee>>();
        DateTimeOffset now = timeProvider.GetUtcNow();

        List<UserPermissionOverride> lapsed = await db.UserPermissionOverrides
            .Where(o => !o.ExpirySwept && o.ExpiresAt != null && o.ExpiresAt < now)
            .OrderBy(o => o.ExpiresAt).ThenBy(o => o.Id)
            .Take(BatchSize)
            .ToListAsync(ct);
        if (lapsed.Count == 0)
        {
            return 0;
        }

        foreach (UserPermissionOverride row in lapsed)
        {
            row.MarkSwept();
        }

        await db.SaveChangesAsync(ct);

        int bumped = 0;
        foreach (Guid userId in lapsed.Select(o => o.UserId).Distinct())
        {
            Employee? employee = await users.FindByIdAsync(userId.ToString());
            // association_docs#262: a null stamp means sign-in was never granted: no token to end, and a stamp would let a role be given.
            if (employee?.SecurityStamp is null)
            {
                continue;
            }

            IdentityResult result = await users.UpdateSecurityStampAsync(employee);
            if (result.Succeeded)
            {
                bumped++;
            }
            else
            {
                logger.LogWarning("Security stamp bump failed for employee {EmployeeId}", userId);
            }
        }

        logger.LogInformation("Permission override expiry: {Overrides} lapsed override(s), {Employees} employee stamp(s) bumped", lapsed.Count, bumped);
        return bumped;
    }
}
