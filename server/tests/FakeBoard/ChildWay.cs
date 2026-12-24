using Owlos.Protocol;

namespace Owlos.FakeBoard;

/// <summary>
/// A child's way, as over ESP-NOW: its packets go into FORWARDs of its
/// gateway's session, and what the server sends it comes out of them
/// (docs/PROTOCOL.md 5, FORWARD). The gateway carries the sealed packets; it
/// cannot open them.
/// </summary>
public sealed class ChildWay : IBoardWay
{
    private readonly BoardClient _gateway;
    private readonly byte[] _address;

    public ChildWay(BoardClient gateway, byte[] address)
    {
        _gateway = gateway;
        _address = address;
    }

    public int MaxPacket => Packets.MaxPacket - Packets.ForwardOverhead;

    public void Send(byte[] packet) => _gateway.ForwardOut(_address, packet);

    public void Start(BoardClient board, CancellationToken stop) => _gateway.Adopt(_address, board);

    public void Dispose()
    {
    }
}
