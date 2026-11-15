using BuildingBlocks;
using Kitchen.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Kitchen.Infrastructure.Jobs;

/// <summary>
/// KV2-K5 (BRD OP-7, D7): ends every operational plan whose end date has passed - daily at 00:30 organisation time (Cairo),
/// the <c>LowStockJob</c> shape (one-minute tick, <see cref="BackgroundLoops.Enabled"/>). It runs once per local day, and
/// catches up after a restart (a missed day is ended on the next tick - <see cref="PlanEvaluator.EndDueAsync"/> is idempotent
/// and ends every plan whose end date is before today, however late). One transaction per run.
/// The same logic is driven by the Development-only route <c>POST /api/kitchen/dev/jobs/plan-end?asOf=</c>.
/// </summary>
internal sealed class PlanEndJob(
    IServiceScopeFactory scopeFactory, TimeProvider timeProvider, IConfiguration configuration, ILogger<PlanEndJob> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeOnly RunAt = new(0, 30);
    private DateOnly _lastRunDay = DateOnly.MinValue;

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
                DateTimeOffset now = timeProvider.GetUtcNow();
                DateOnly today = OrganizationCalendar.ToLocalDate(now);
                if (today == _lastRunDay || TimeOnly.FromDateTime(OrganizationCalendar.ToLocalTime(now)) < RunAt)
                {
                    continue;
                }

                int changed = await RunAsync(today, stoppingToken);
                _lastRunDay = today;
                if (changed > 0)
                {
                    logger.LogInformation("Plan end job: {Count} operational plan(s) ended as of {Date}", changed, today);
                }
            }
            catch (OperationCanceledException)
            {
                // Host shutting down.
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Plan end job cycle failed");
            }
        }
    }

    /// <summary>One run as of <paramref name="asOf"/> in its own transaction.</summary>
    public async Task<int> RunAsync(DateOnly asOf, CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        KitchenDbContext db = scope.ServiceProvider.GetRequiredService<KitchenDbContext>();
        await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(ct);
        int changed = await PlanEvaluator.EndDueAsync(db, asOf, seasonId: null, force: false, timeProvider.GetUtcNow().UtcDateTime, ct);
        await tx.CommitAsync(ct);
        return changed;
    }
}
