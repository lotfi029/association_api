using System.Threading;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Hr.Infrastructure.Authentication;

/// <summary>
/// FIX-2 (Part E). <c>refresh_tokens</c> grows one row per login/refresh and nothing ever deleted
/// from it before this - a revoked or naturally expired row stayed forever. Mirrors
/// <c>BuildingBlocks.Outbox.OutboxProcessor</c>'s own shape (a <see cref="BackgroundService"/>
/// gated by <see cref="BackgroundLoops.Enabled"/>, one scope per sweep) but simpler - no
/// wake-on-write signal, since pruning has no latency requirement the way outbox delivery does; a
/// periodic sweep is the whole design.
/// <para>
/// <b>Only rows past their OWN <c>ExpiresAt</c> are deleted - a revoked-but-not-yet-expired row is
/// kept.</b> A revoked row's continued existence is what <c>RefreshTokenHandler</c>'s reuse-
/// detection depends on (presenting an already-revoked token is the signal treated as compromise,
/// A3) - pruning it the moment it is revoked would silently disable that detection for any replay
/// attempted before the token's original expiry. <c>ExpiresAt &lt;= now</c> alone already captures
/// both "naturally expired, never used again" and "revoked and its original window has since
/// passed too" - a revoked row past <c>RefreshTokenHandler</c>'s short retry window is never treated
/// as reusable regardless of this loop's cadence (the handler checks <c>IsRevoked</c> before it ever
/// checks <c>ExpiresAt</c>).
/// </para>
/// </summary>
internal sealed class RefreshTokenPruningService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IConfiguration configuration,
    ILogger<RefreshTokenPruningService> logger) : BackgroundService
{
    private readonly TimeSpan _interval = TimeSpan.FromHours(
        int.TryParse(configuration["RefreshTokens:PruneIntervalHours"], out int hours) ? hours : 24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!BackgroundLoops.Enabled(configuration))
        {
            return;
        }

        using var timer = new PeriodicTimer(_interval);
        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await PruneAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Host shutting down - loop condition above ends the loop.
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Refresh token pruning cycle failed");
            }
        }
    }

    /// <summary>Not private, so a manual "flush now" trigger could drive it directly, matching
    /// <c>OutboxProcessor.ProcessPendingAsync</c>'s own precedent.</summary>
    public async Task PruneAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        HrDbContext db = scope.ServiceProvider.GetRequiredService<HrDbContext>();

        DateTimeOffset now = timeProvider.GetUtcNow();
        int deleted = await db.RefreshTokens
            .Where(t => t.ExpiresAt <= now)
            .ExecuteDeleteAsync(ct);

        if (deleted > 0)
        {
            logger.LogInformation("Pruned {Count} expired refresh token(s)", deleted);
        }

        // SEC-3: login throttle rows (hr.login_throttles, raw SQL - not an EF entity) older than a
        // day and no longer blocking are dead weight.
        DateTimeOffset cutoff = now.AddDays(-1);
        int throttles = await db.Database.ExecuteSqlAsync(
            $"""DELETE FROM hr.login_throttles WHERE "WindowStartedAt" < {cutoff} AND ("BlockedUntil" IS NULL OR "BlockedUntil" < {now})""",
            ct);
        if (throttles > 0)
        {
            logger.LogInformation("Pruned {Count} stale login throttle row(s)", throttles);
        }
    }
}
