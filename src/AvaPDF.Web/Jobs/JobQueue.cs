using System.Threading.Channels;

namespace AvaPDF.Web.Jobs;

/// <summary>
/// Bounded queue between the UI and the workers. Bounding it is what keeps a burst of browser
/// requests from starting more PDF jobs than the container has memory for.
/// </summary>
public sealed class JobQueue
{
    private readonly Channel<JobTicket> _channel = Channel.CreateBounded<JobTicket>(
        new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false
        });

    public ChannelReader<JobTicket> Reader => _channel.Reader;

    public ValueTask EnqueueAsync(JobTicket ticket, CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(ticket, cancellationToken);
}
