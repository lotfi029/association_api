using BuildingBlocks;
using BuildingBlocks.Persistence;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Meals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Kitchen.Infrastructure.Jobs;

/// <summary>
/// K8/D-KIT-16. Mirrors <c>LowStockJob</c>'s own shape (a <see cref="BackgroundService"/> gated by
/// <see cref="BackgroundLoops.Enabled"/>, ticking on a short fixed kernel timer and self-throttling
/// against the configured interval) with one difference: the interval
/// (<c>Kitchen:MealExpiryJobIntervalMinutes</c>, default 5) is plain <see cref="IConfiguration"/>,
/// not a live DB <c>Setting</c> - Kitchen has no settings table (out of this module's own scope,
/// matching N7/N9's own recorded gap for the two Inventory settings that shipped as hardcoded
/// constants before N9 built one).
/// <para>
/// <b>R8: one batch per transaction, not one big sweep-then-save</b> - each candidate batch gets
/// its own <c>SELECT ... FOR UPDATE</c>, re-checked, written off, and committed independently, so
/// one batch's failure (a concurrent distribution draining it between the candidate scan and the
/// lock) never blocks or rolls back another. Deduplication is <see cref="MealBatch.RemainingQty"/>
/// reaching zero, not a separate notified-at flag the way <c>LowStockJob</c> needs (a written-off
/// batch simply stops matching the candidate query's own <c>RemainingQty &gt; 0</c> condition on
/// the next tick - "a second tick is a no-op" falls out of that, not a dedicated guard).
/// </para>
/// <para>
/// <b>AMS0002-exempt, per-method</b> - system-wide background work with no caller to scope by, the
/// identical shape <c>LowStockJob</c> already has. Kitchen's non-handler-helper AMS0002 list gains
/// its 7th class here (alongside K8's own <c>MealStockEngine</c>).
/// </para>
/// </summary>
internal sealed class MealExpiryWriteOffJob(
    IServiceScopeFactory scopeFactory, TimeProvider timeProvider, IConfiguration configuration, ILogger<MealExpiryWriteOffJob> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(1);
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
                await CheckAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Host shutting down - loop condition above ends the loop.
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Meal expiry write-off cycle failed");
            }
        }
    }

    /// <summary>Not private, so a manual "check now" trigger could drive it directly, matching
    /// <c>LowStockJob.CheckAsync</c>'s own precedent.</summary>
#pragma warning disable AMS0002 // system-wide background work, no caller to scope by; see class doc comment
    public async Task CheckAsync(CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        int intervalMinutes = configuration.GetValue("Kitchen:MealExpiryJobIntervalMinutes", 5);
        if (now - _lastRunAt < TimeSpan.FromMinutes(intervalMinutes))
        {
            return;
        }

        _lastRunAt = now;

        List<Guid> candidateIds;
        await using (AsyncServiceScope probeScope = scopeFactory.CreateAsyncScope())
        {
            KitchenDbContext probeDb = probeScope.ServiceProvider.GetRequiredService<KitchenDbContext>();
            candidateIds = await probeDb.MealBatches
                .Where(b => b.UseByUtc <= now.UtcDateTime && b.RemainingQty > 0)
                .Select(b => b.Id)
                .ToListAsync(ct);
        }

        int writtenOff = 0;
        foreach (Guid batchId in candidateIds)
        {
            if (await WriteOffOneAsync(batchId, ct))
            {
                writtenOff++;
            }
        }

        if (writtenOff > 0)
        {
            logger.LogInformation("Wrote off {Count} expired meal batch(es)", writtenOff);
        }
    }

    private async Task<bool> WriteOffOneAsync(Guid batchId, CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        KitchenDbContext db = scope.ServiceProvider.GetRequiredService<KitchenDbContext>();

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

        List<Guid> locked = await db.Database
            .SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM kit."MealBatches" WHERE "Id" = {batchId} FOR UPDATE""")
            .ToListAsync(ct);
        if (locked.Count == 0)
        {
            await transaction.RollbackAsync(ct);
            return false;
        }

        MealBatch? batch = await db.MealBatches.FirstOrDefaultAsync(b => b.Id == batchId, ct);
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (batch is null || batch.UseByUtc > nowUtc || batch.RemainingQty <= 0)
        {
            // Re-check failed - a concurrent distribution drained it, or it isn't expired after
            // all by the time the lock was acquired. Nothing to do.
            await transaction.RollbackAsync(ct);
            return false;
        }

        decimal quantity = batch.RemainingQty;
        bool decremented = await MealStockEngine.TryDecrementAsync(db, batch.Id, quantity, ct);
        if (!decremented)
        {
            await transaction.RollbackAsync(ct);
            return false;
        }

        string number = await DocumentNumbering.NextAsync(db, "kmx_number_seq", "KMX", 6, ct);
        MealWaste waste = MealWaste.Create(number, batch.KitchenId, batch.Id, quantity, MealWasteReason.Expired, "Automatic expiry write-off.", employeeId: null).ValueOrThrow();
        db.MealWaste.Add(waste);

        MealLedgerWriter.Record(db, batch.Id, -quantity, MealTransactionType.Wasted, nowUtc, nameof(MealWaste), waste.Id, employeeId: null);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
#pragma warning restore AMS0002
}
