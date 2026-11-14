using BuildingBlocks;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure.MealOut;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Kitchen.Infrastructure.Jobs;

/// <summary>
/// KV2-K8 (BRD MB-6, K3): expired meal batches are not distributed - this job wastes what remains of every batch whose use-by has
/// passed (reason Expired, no employee), every 15 minutes (the <c>LowStockJob</c> shape, one-minute tick). Idempotent: a wasted
/// batch has nothing left. Driven in Development by <c>POST /api/kitchen/dev/jobs/meal-expiry?asOfUtc=</c>.
/// </summary>
internal sealed class MealExpiryJob(
    IServiceScopeFactory scopeFactory, TimeProvider timeProvider, IConfiguration configuration, ILogger<MealExpiryJob> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RunEvery = TimeSpan.FromMinutes(15);
    private DateTimeOffset _lastRunAt = DateTimeOffset.MinValue;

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
                if (now - _lastRunAt < RunEvery)
                {
                    continue;
                }

                _lastRunAt = now;
                await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
                KitchenDbContext db = scope.ServiceProvider.GetRequiredService<KitchenDbContext>();
                await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(stoppingToken);
                int wasted = await RunAsync(db, now.UtcDateTime, stoppingToken);
                await tx.CommitAsync(stoppingToken);
                if (wasted > 0)
                {
                    logger.LogInformation("Meal expiry job: {Count} expired batch(es) wasted", wasted);
                }
            }
            catch (OperationCanceledException)
            {
                // Host shutting down.
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Meal expiry job cycle failed");
            }
        }
    }

#pragma warning disable AMS0002 // system-wide background work, no caller to scope by
    /// <summary>Wastes the remaining servings of every batch expired as of <paramref name="asOfUtc"/>. Saves; returns the batches.</summary>
    public static async Task<int> RunAsync(KitchenDbContext db, DateTime asOfUtc, CancellationToken ct)
    {
        List<MealBatch> expired = await db.MealBatches.Where(b => b.RemainingQty > 0 && b.UseByUtc <= asOfUtc).OrderBy(b => b.Id).ToListAsync(ct);
        foreach (MealBatch batch in expired)
        {
            await MealWasteWriter.WasteAsync(db, batch, batch.RemainingQty, MealWasteReason.Expired, "انتهت الصلاحية", null, null, takeFromBatch: true, asOfUtc, ct);
        }

        await db.SaveChangesAsync(ct);
        return expired.Count;
    }
#pragma warning restore AMS0002
}
