using System.Threading.Channels;

namespace ServiceDesk.Application.Features.Ai;

/// <summary>
/// New tickets waiting for their smart suggestions. Creating a ticket only enqueues it, so the requester gets the
/// ticket number without waiting for the analysis; a background worker drains the queue. If the queue is full or the
/// process stops, nothing is lost: a ticket without suggestions is analysed when a technician first opens them.
/// </summary>
public sealed class TicketAnalysisQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateBounded<Guid>(new BoundedChannelOptions(10_000)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
    });

    public void Enqueue(Guid ticketId) => _channel.Writer.TryWrite(ticketId);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}
