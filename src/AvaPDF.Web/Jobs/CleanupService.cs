using AvaPDF.Web.Storage;

namespace AvaPDF.Web.Jobs;

/// <summary>
/// Deletes uploads and finished jobs past their retention window. Server disk is the one resource a
/// user can exhaust just by uploading; without this the volume fills up silently.
/// </summary>
public sealed class CleanupService(LocalFileStore store, WebOptions options, ILogger<CleanupService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.CleanupInterval);
        do
        {
            try
            {
                store.Cleanup(DateTime.UtcNow);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Cleanup pass failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
