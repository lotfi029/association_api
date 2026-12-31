using BuildingBlocks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Notifications.Infrastructure.Pushing;

/// <summary>Sends what is saved, at once and beside everything else: a slow push server holds up neither the check nor a request. Several
/// send side by side, so a slow one does not hold up the others' pushes either.</summary>
internal sealed class PushLoop(
    IServiceScopeFactory scopeFactory, PushSignal signal, TimeProvider timeProvider, IConfiguration configuration, IOptions<PushOptions> options,
    ILogger<PushLoop> logger) : BackgroundService
{
    private const int Senders = 8;
    private static readonly TimeSpan LooksEvery = TimeSpan.FromMinutes(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        BackgroundLoops.Enabled(configuration) && options.Value.IsOn
            ? Task.WhenAll(Enumerable.Range(0, Senders).Select(n => SendAsync(looksByTheClock: n == 0, stoppingToken)))
            : Task.CompletedTask;

    private async Task SendAsync(bool looksByTheClock, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<PushSending>().SendNextAsync(ct))
                {
                    continue;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Sending pushes failed; it goes on in {Pause}", LooksEvery);
                await Task.Delay(LooksEvery, timeProvider, ct);
                continue;
            }

            await signal.WaitAsync(looksByTheClock ? LooksEvery : Timeout.InfiniteTimeSpan, ct);
        }
    }
}
