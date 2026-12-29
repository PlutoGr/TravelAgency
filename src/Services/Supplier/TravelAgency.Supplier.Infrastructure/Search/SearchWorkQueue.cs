using System.Threading.Channels;

namespace TravelAgency.Supplier.Infrastructure.Search;

public sealed class SearchWorkQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions
    {
        SingleReader = false,
        SingleWriter = false
    });

    public void Enqueue(Guid sessionId) => _channel.Writer.TryWrite(sessionId);

    public ChannelReader<Guid> Reader => _channel.Reader;
}
