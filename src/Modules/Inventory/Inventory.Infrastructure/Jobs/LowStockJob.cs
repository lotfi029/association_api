using BuildingBlocks;
using BuildingBlocks.Outbox;
using Inventory.Contracts.Events;
using Inventory.Domain;
using Inventory.Domain.Products;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Inventory.Infrastructure.Jobs;

/// <summary>
/// N9. Mirrors <c>Hr.Infrastructure.Authentication.RefreshTokenPruningService</c>'s own shape (a
/// <see cref="BackgroundService"/> gated by <see cref="BackgroundLoops.Enabled"/>) with one
/// difference: the poll interval (<c>Inventory.LowStockCheckIntervalMinutes</c>) is a live DB
/// <c>Setting</c>, not <see cref="IConfiguration"/> read once at construction - a
/// <see cref="BackgroundService"/> constructor cannot do an async DB read, so this ticks on a
/// short fixed one-minute kernel timer and self-throttles against the CURRENT setting value each
/// tick, letting an admin change the interval without a restart.
/// <para>
/// <b>Once per crossing, not once per run</b> (<see cref="ProductStockLevel.LowStockNotifiedAt"/>,
/// N1's own dedup field): a product already below its minimum is skipped on a later tick, and a
/// product that recovers above its minimum has its own notification cleared so a future crossing
/// fires again.
/// </para>
/// <para>
/// <b>AMS0002-exempt (FIX-5/INV-FIX-0):</b> FIX-5 widened condition (a) past the handler-class
/// boundary, so <see cref="CheckAsync"/>'s own <c>DbSet&lt;Stock&gt;</c> read is now visible.
/// Suppressed per-method: this is system-wide background work with no caller to scope by - the
/// job sums every warehouse's stock for a product against its org-wide minimum, which is the
/// point of the check, not a gap to close.
/// </para>
/// </summary>
internal sealed class LowStockJob(
    IServiceScopeFactory scopeFactory, TimeProvider timeProvider, IConfiguration configuration, ILogger<LowStockJob> logger) : BackgroundService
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
                logger.LogError(ex, "Low stock check cycle failed");
            }
        }
    }

    /// <summary>Not private, so a manual "check now" trigger could drive it directly, matching
    /// <c>RefreshTokenPruningService.PruneAsync</c>'s own precedent.</summary>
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

        List<ProductStockLevel> levels = await db.ProductStockLevels.ToListAsync(ct);
        // RVF: one grouped sum for every (product, warehouse) with a minimum - never one query per level.
        // UOM: the minimum is in the product's default unit.
        Dictionary<(Guid, Guid), decimal> held = (await db.Stock.InDefaultUnit(db)
                .Where(st => db.ProductStockLevels.Any(l => l.ProductId == st.ProductId && l.WarehouseId == st.WarehouseId))
                .GroupBy(st => new { st.ProductId, st.WarehouseId })
                .Select(g => new { g.Key.ProductId, g.Key.WarehouseId, Quantity = g.Sum(st => st.Quantity) })
                .ToListAsync(ct))
            .ToDictionary(x => (x.ProductId, x.WarehouseId), x => x.Quantity);
        int raised = 0;
        foreach (ProductStockLevel level in levels)
        {
            decimal currentQuantity = held.GetValueOrDefault((level.ProductId, level.WarehouseId));

            if (currentQuantity < level.MinimumQuantity)
            {
                if (level.LowStockNotifiedAt is null)
                {
                    db.Outbox().Enqueue(new StockBelowMinimum(Guid.CreateVersion7(), now, level.ProductId, level.WarehouseId, currentQuantity, level.MinimumQuantity));
                    level.MarkLowStockNotified(now.UtcDateTime);
                    raised++;
                }
            }
            else if (level.LowStockNotifiedAt is not null)
            {
                level.ClearLowStockNotification();
            }
        }

        if (raised > 0)
        {
            logger.LogInformation("Raised {Count} low-stock alert(s)", raised);
        }

        await db.SaveChangesAsync(ct);
    }
#pragma warning restore AMS0002
}
