using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Web.Storage;

namespace AvaPDF.Web.Jobs;

/// <summary>
/// Runs queued jobs outside any Blazor circuit, so closing the tab does not cancel work and a slow
/// PDF never blocks the UI thread.
/// </summary>
public sealed class JobWorker(
    JobQueue queue,
    JobRegistry registry,
    JobRequestFactory factory,
    PdfJobService jobs,
    WebOptions options,
    ILogger<JobWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable
            .Range(0, Math.Max(1, options.MaxConcurrentJobs))
            .Select(_ => RunWorkerAsync(stoppingToken)));

    private async Task RunWorkerAsync(CancellationToken stoppingToken)
    {
        await foreach (var ticket in queue.Reader.ReadAllAsync(stoppingToken))
        {
            var record = registry.Get(ticket.Id);
            if (record is null)
            {
                logger.LogWarning("Job {JobId} disappeared before it started", ticket.Id);
                continue;
            }

            registry.Start(record);
            var output = new JobOutputTarget(record.Directory);
            var progress = new Progress<PdfOperationProgress>(update => registry.Progress(record, update.Percent, update.Message));
            try
            {
                var result = await jobs.ExecuteAsync(factory.Create(ticket, output), progress, stoppingToken);
                registry.Succeed(record, output.CreatedPaths, result.ConversionWarnings, result.Message);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                registry.Fail(record, "服务正在停止，任务已中断。");
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Job {JobId} ({Kind}) failed", record.Id, record.Kind);
                registry.Fail(record, exception.Message);
            }
        }
    }
}
