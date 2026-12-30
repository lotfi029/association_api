using BuildingBlocks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Notifications.Infrastructure.Check;

/// <summary>When the check runs: at the start, then after a save but never sooner than <see cref="NotificationOptions.CheckGapSeconds"/>
/// after the last run, and every <see cref="NotificationOptions.CheckEverySeconds"/> with no save.</summary>
internal sealed class NotificationLoop(
    IServiceScopeFactory scopeFactory,
    SaveSignal saves,
    TimeProvider timeProvider,
    IConfiguration configuration,
    IOptions<NotificationOptions> options,
    ILogger<NotificationLoop> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!BackgroundLoops.Enabled(configuration))
        {
            return;
        }

        var gap = TimeSpan.FromSeconds(options.Value.CheckGapSeconds);
        var every = TimeSpan.FromSeconds(options.Value.CheckEverySeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await RunAsync(stoppingToken) is { } tooSoon)
                {
                    await Task.Delay(tooSoon, timeProvider, stoppingToken);
                    continue;
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "The notification check failed; it runs again in {Gap}", gap);
                await Task.Delay(gap, timeProvider, stoppingToken);
                continue;
            }

            await Task.Delay(gap, timeProvider, stoppingToken);
            await saves.WaitAsync(every > gap ? every - gap : TimeSpan.Zero, stoppingToken);
        }
    }

    private async Task<TimeSpan?> RunAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationCheck>().RunAsync(ct);
    }
}
