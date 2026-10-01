using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BuildingBlocks.Web.Files;

/// <summary>
/// RV2 (X-L3): a process that dies between <see cref="FileStorage.WriteTempAsync"/> and
/// <see cref="FileStorage.Commit"/>/<see cref="FileStorage.DeleteAsync"/> leaves a <c>.tmp</c> file that
/// nothing ever removed. Once at startup, this deletes every <c>*.tmp</c> under the storage root older
/// than one hour - far longer than any upload request lives. Not a BR-007 delete: a temp file was never
/// a business record (its metadata row never committed, or it would have been moved to its final name).
/// Runs in the background so a large tree never delays startup; a failure is logged, never thrown.
/// </summary>
internal sealed class TempFileSweeper(
    IOptions<FileStorageOptions> options, IHostEnvironment env, TimeProvider timeProvider, ILogger<TempFileSweeper> logger)
    : BackgroundService
{
    public static readonly TimeSpan MinimumAge = TimeSpan.FromHours(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Run(() => Sweep(stoppingToken), stoppingToken);

    private void Sweep(CancellationToken ct)
    {
        try
        {
            string root = FileStorage.RootFullPath(options.Value, env);
            if (!Directory.Exists(root))
            {
                return;
            }

            DateTime cutoff = timeProvider.GetUtcNow().UtcDateTime - MinimumAge;
            int deleted = 0;
            foreach (string path in Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                if (File.GetLastWriteTimeUtc(path) < cutoff)
                {
                    File.Delete(path);
                    deleted++;
                }
            }

            if (deleted > 0)
            {
                logger.LogInformation("Removed {Count} stale temporary upload file(s) older than {Age}", deleted, MinimumAge);
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutting down.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The stale temporary upload sweep failed");
        }
    }
}
