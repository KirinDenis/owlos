namespace Owlos.FakeBoard;

/// <summary>How a board's packets reach the server: its own UDP socket (UdpWay), or its gateway's session (ChildWay).</summary>
public interface IBoardWay : IDisposable
{
    /// <summary>The largest packet this way carries.</summary>
    int MaxPacket { get; }

    void Send(byte[] packet);

    /// <summary>The way starts handing the packets that come to the board.</summary>
    void Start(BoardClient board, CancellationToken stop);
}
