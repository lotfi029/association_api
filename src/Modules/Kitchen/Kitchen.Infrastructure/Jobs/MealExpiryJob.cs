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
/// passed (reason Expired, no employee), every 15 minutes (a one-minute tick; <see cref="EverySecondsKey"/> for a test stack that cannot
/// wait for it). Idempotent: a wasted
/// batch has nothing left. Driven in Development by <c>POST /api/kitchen/dev/jobs/meal-expiry?asOfUtc=</c>.
/// </summary>
internal sealed class MealExpiryJob(
    IServiceScopeFactory scopeFactory, TimeProvider timeProvider, SaveSignal saves, IConfiguration configuration, ILogger<MealExpiryJob> logger) : BackgroundService
{
    /// <summary>The seconds between two runs, for a test stack (scripts/kproof/stack/compose.yml). Production needs no such setting: without it
    /// the job runs every 15 minutes.</summary>
    public const string EverySecondsKey = "Kitchen:MealExpiryEverySeconds";

    private readonly TimeSpan _runEvery = TimeSpan.FromSeconds(int.TryParse(configuration[EverySecondsKey], out int seconds) && seconds > 0 ? seconds : 15 * 60);
    private DateTimeOffset _lastRunAt = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!BackgroundLoops.Enabled(configuration))
        {
            return;
        }

        var tick = TimeSpan.FromMinutes(1);
        using var timer = new PeriodicTimer(_runEvery < tick ? _runEvery : tick);
        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                DateTimeOffset now = timeProvider.GetUtcNow();
                if (now - _lastRunAt < _runEvery)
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
                    saves.Nudge(); // whoever hands meals out is told of them in one notification (association_docs#301)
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

    /// <summary>Wastes the remaining servings of every batch expired as of <paramref name="asOfUtc"/>. Saves; returns the batches.</summary>
    public static async Task<int> RunAsync(KitchenDbContext db, DateTime asOfUtc, CancellationToken ct)
    {
        // KV2-RV (30): the batches are locked before their remaining servings are read - a dispatch holds the same rows FOR UPDATE,
        // so the job never wastes servings a distribution took meanwhile. A batch someone holds is left for the next run.
        Guid[] ids = [.. await db.Database.SqlQuery<Guid>(
            $"SELECT \"Id\" AS \"Value\" FROM kit.\"MealBatches\" WHERE \"RemainingQty\" > 0 AND \"UseByUtc\" <= {asOfUtc} ORDER BY \"Id\" FOR UPDATE SKIP LOCKED").ToListAsync(ct)];
        List<MealBatch> expired = ids.Length == 0 ? [] : await db.MealBatches.Where(b => ids.Contains(b.Id) && b.RemainingQty > 0).OrderBy(b => b.Id).ToListAsync(ct);
        foreach (MealBatch batch in expired)
        {
            await MealWasteWriter.WasteAsync(db, batch, batch.RemainingQty, MealWasteReason.Expired, "انتهت الصلاحية", null, null, takeFromBatch: true, asOfUtc, ct);
        }

        await db.SaveChangesAsync(ct);
        return expired.Count;
    }
}
