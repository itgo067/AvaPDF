namespace AvaPDF.Web.Jobs;

/// <summary>
/// Pushes jobs that were running when the service stopped back into the queue. Registration order
/// matters: this starts before <see cref="JobWorker"/>, so resumed tickets are already waiting when
/// the workers begin reading.
/// </summary>
public sealed class JobResumeService(JobRegistry registry, JobQueue queue, ILogger<JobResumeService> logger)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var tickets = registry.TakeResumable();
        if (tickets.Count == 0)
        {
            return;
        }

        foreach (var ticket in tickets)
        {
            try
            {
                await queue.EnqueueAsync(ticket, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        logger.LogInformation("已把 {Count} 个上次未完成的任务重新排队。", tickets.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
