using System.Threading.Channels;

namespace Owlos.Application;

/// <summary>
/// The server's news, in memory: whoever subscribes gets every event from
/// then on - of one owner (a panel), or all of them (the gateway). A
/// listener that falls behind loses its oldest events, never the server's
/// time: Publish does not wait.
/// </summary>
public sealed class LiveHub
{
    /// <summary>Events one listener may be behind before the oldest are dropped.</summary>
    public const int Backlog = 256;

    private readonly object _lock = new();
    private readonly List<LiveSubscription> _listeners = new();

    public LiveSubscription Subscribe(Guid? ownerId)
    {
        Channel<LiveEvent> channel = Channel.CreateBounded<LiveEvent>(new BoundedChannelOptions(Backlog)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        LiveSubscription s = new LiveSubscription(this, ownerId, channel);
        lock (_lock)
        {
            _listeners.Add(s);
        }

        return s;
    }

    public void Publish(LiveEvent e)
    {
        LiveSubscription[] listeners;
        lock (_lock)
        {
            listeners = _listeners.ToArray();
        }

        foreach (LiveSubscription s in listeners)
        {
            if (s.OwnerId is null || s.OwnerId == e.OwnerId)
            {
                s.Writer.TryWrite(e);
            }
        }
    }

    /// <summary>How many listeners of this owner there are now (the open live pages).</summary>
    public int CountOf(Guid ownerId)
    {
        lock (_lock)
        {
            return _listeners.Count(s => s.OwnerId == ownerId);
        }
    }

    public int Listeners
    {
        get
        {
            lock (_lock)
            {
                return _listeners.Count;
            }
        }
    }

    internal void Remove(LiveSubscription s)
    {
        lock (_lock)
        {
            _listeners.Remove(s);
        }
    }
}
