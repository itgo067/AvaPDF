using System.Threading.Channels;

namespace AvaPDF.Web.Jobs;

/// <summary>
/// Bounded queue between the UI and the workers. Bounding it is what keeps a burst of browser
/// requests from starting more PDF jobs than the container has memory for; a full queue is reported
/// to the caller instead of silently buffering more work.
/// </summary>
public sealed class JobQueue
{
    private readonly Channel<JobTicket> _channel;

    public JobQueue(WebOptions options)
    {
        _channel = Channel.CreateBounded<JobTicket>(
            new BoundedChannelOptions(Math.Max(1, options.MaxQueuedJobs))
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = false,
                SingleWriter = false
            });
    }

    public ChannelReader<JobTicket> Reader => _channel.Reader;

    /// <summary>False when the queue is full: callers turn that into "try again later", not a wait.</summary>
    public bool TryEnqueue(JobTicket ticket) => _channel.Writer.TryWrite(ticket);

    public ValueTask EnqueueAsync(JobTicket ticket, CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(ticket, cancellationToken);
}
