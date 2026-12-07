using AvaPDF.Domain;
using AvaPDF.Web;
using AvaPDF.Web.Jobs;
using Xunit;

namespace AvaPDF.Tests;

/// <summary>
/// The queue is the only thing standing between a browser and the server's memory. When it is full
/// the request must be told so, instead of quietly waiting or growing the backlog.
/// </summary>
public sealed class WebQueueTests
{
    [Fact]
    public void Full_queue_reports_busy_instead_of_waiting()
    {
        var queue = new JobQueue(new WebOptions { MaxQueuedJobs = 1 });
        var ticket = new JobTicket("a", PdfOperationKind.Merge, [], new JobParameters());

        Assert.True(queue.TryEnqueue(ticket));
        Assert.False(queue.TryEnqueue(ticket with { Id = "b" }));
    }

    [Fact]
    public void Queue_is_at_least_one_slot_even_when_configured_to_zero()
    {
        var queue = new JobQueue(new WebOptions { MaxQueuedJobs = 0 });

        Assert.True(queue.TryEnqueue(new JobTicket("a", PdfOperationKind.Merge, [], new JobParameters())));
        Assert.False(queue.TryEnqueue(new JobTicket("b", PdfOperationKind.Merge, [], new JobParameters())));
    }
}
