using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Owlos.Server.Boards;

/// <summary>
/// A session's items in order (BoardSession), for its one loop. Packets, ticks and a child's packets going out wait Backlog at
/// most: past it they are dropped, and each comes again by itself (the controller sends its packet again, the next tick comes).
/// The news and the end are never dropped: a session that is behind still hears that its key changed, or that it must stop.
/// </summary>
public sealed class SessionInbox
{
    private readonly Channel<SessionItem> _items = Channel.CreateUnbounded<SessionItem>(new UnboundedChannelOptions { SingleReader = true });
    private readonly int _backlog;
    // How many of the items waiting may be dropped.
    private int _behind;

    public SessionInbox(int backlog)
    {
        _backlog = backlog;
    }

    /// <summary>An item for the loop; false when it is dropped: one that may be, Backlog behind, or any once the inbox is closed.</summary>
    public bool Post(SessionItem item)
    {
        bool mayDrop = MayDrop(item);
        if (mayDrop && Interlocked.Increment(ref _behind) > _backlog)
        {
            Interlocked.Decrement(ref _behind);
            return false;
        }

        if (_items.Writer.TryWrite(item))
        {
            return true;
        }

        if (mayDrop)
        {
            Interlocked.Decrement(ref _behind);
        }

        return false;
    }

    /// <summary>The items, one at a time, until the inbox is closed or stop.</summary>
    public async IAsyncEnumerable<SessionItem> ReadAll([EnumeratorCancellation] CancellationToken stop)
    {
        await foreach (SessionItem item in _items.Reader.ReadAllAsync(stop))
        {
            if (MayDrop(item))
            {
                Interlocked.Decrement(ref _behind);
            }

            yield return item;
        }
    }

    /// <summary>No item more: the session is over.</summary>
    public void Close() => _items.Writer.TryComplete();

    /// <summary>What comes again by itself when it is dropped: a packet (the controller sends it again), a tick, a child's packet going out.</summary>
    public static bool MayDrop(SessionItem item) => item is PacketItem or TickItem or ForwardOutItem;
}
