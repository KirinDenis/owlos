using System.Threading.Channels;

namespace Owlos.Application;

/// <summary>One listener of the LiveHub: read its events from Reader; Dispose ends it.</summary>
public sealed class LiveSubscription : IDisposable
{
    private readonly LiveHub _hub;
    private readonly Channel<LiveEvent> _channel;

    internal LiveSubscription(LiveHub hub, Guid? ownerId, Channel<LiveEvent> channel)
    {
        _hub = hub;
        OwnerId = ownerId;
        _channel = channel;
    }

    /// <summary>The owner whose events come; null: everyone's.</summary>
    public Guid? OwnerId { get; }

    public ChannelReader<LiveEvent> Reader => _channel.Reader;

    internal ChannelWriter<LiveEvent> Writer => _channel.Writer;

    public void Dispose()
    {
        _hub.Remove(this);
        _channel.Writer.TryComplete();
    }
}
