using BuildingBlocks;
using BuildingBlocks.Outbox;
using Inventory.Contracts.Events;
using Inventory.Domain;
using Inventory.Domain.Batches;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Inventory.Infrastructure.Jobs;

/// <summary>
/// N9. FR-BAT-005: flags a batch expiring within <c>Inventory.ExpiryWarningDays</c> that still
/// carries real stock somewhere (an already-fully-consumed or never-stocked batch has nothing left
/// to warn about). Same shape as <see cref="LowStockJob"/> - a short fixed kernel tick,
/// self-throttled against the live <c>Inventory.LowStockCheckIntervalMinutes</c> interval
/// (deliberately shared with the low-stock job rather than a second interval setting FR §20 does
/// not declare one for), and <see cref="ProductBatch.ExpiryNotifiedAt"/> as the once-per-batch
/// dedup, cleared if the batch's own expiry date is ever pushed back out past the warning
/// window.
/// </summary>
/// <remarks>
/// <b>AMS0002-exempt (FIX-5/INV-FIX-0):</b> FIX-5 widened condition (a) past the handler-class
/// boundary, so <see cref="CheckAsync"/>'s own <c>DbSet&lt;Stock&gt;</c> read is now visible.
/// Suppressed per-method for the identical reason as <see cref="LowStockJob"/>: system-wide
/// background work with no caller to scope by.
/// </remarks>
internal sealed class ExpiryAlertJob(
    IServiceScopeFactory scopeFactory, TimeProvider timeProvider, IConfiguration configuration, ILogger<ExpiryAlertJob> logger) : BackgroundService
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
                logger.LogError(ex, "Expiry alert cycle failed");
            }
        }
    }

    /// <summary>Not private, so a manual "check now" trigger could drive it directly.</summary>
#pragma warning disable AMS0002 // system-wide background work, no caller to scope by; see class doc comment
    public async Task CheckAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        InventoryDbContext db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        DateTimeOffset now = timeProvider.GetUtcNow();
        int intervalMinutes = await InventorySettingsReader.GetIntAsync(db, SettingKeys.LowStockCheckIntervalMinutes, 60, ct);
        if (now - _lastRunAt < TimeSpan.FromMinutes(intervalMinutes))
        {
            return;
        }

        _lastRunAt = now;

        int warningDays = await InventorySettingsReader.GetIntAsync(db, SettingKeys.ExpiryWarningDays, 30, ct);
        DateOnly today = OrganizationCalendar.ToLocalDate(now);
        DateOnly warningHorizon = today.AddDays(warningDays);

        // RVF: one set-based read of the batches still to notify - in the window, not yet notified, with stock somewhere
        // (every batch that ever expired was loaded and probed one query each before).
        List<ProductBatch> candidates = await db.ProductBatches
            .Where(b => b.ExpiryDate != null && b.ExpiryDate <= warningHorizon && b.ExpiryNotifiedAt == null
                && db.Stock.Any(s => s.BatchId == b.Id && s.Quantity > 0))
            .ToListAsync(ct);

        int raised = 0;
        foreach (ProductBatch batch in candidates)
        {
            db.Outbox().Enqueue(new StockExpiringSoon(Guid.CreateVersion7(), now, batch.Id, batch.ProductId, batch.ExpiryDate!.Value));
            batch.MarkExpiryNotified(now.UtcDateTime);
            raised++;
        }

        // A batch whose expiry no longer falls within the window (extended by a data correction)
        // has its notification cleared, so a genuine future re-entry into the window fires again.
        List<ProductBatch> stale = await db.ProductBatches
            .Where(b => b.ExpiryNotifiedAt != null && (b.ExpiryDate == null || b.ExpiryDate > warningHorizon))
            .ToListAsync(ct);

        foreach (ProductBatch batch in stale)
        {
            batch.ClearExpiryNotification();
        }

        if (raised > 0)
        {
            logger.LogInformation("Raised {Count} expiry alert(s)", raised);
        }

        await db.SaveChangesAsync(ct);
    }
#pragma warning restore AMS0002
}
