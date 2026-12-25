namespace Owlos.Protocol;

/// <summary>
/// ACK (docs/PROTOCOL.md 5): the seq of the packet acknowledged, and More by
/// what it acknowledges - a START's status, a DATA's next chunk, a DONE's
/// result, a REPORT's open wishes, a PING's server clock.
/// </summary>
public sealed record Ack(uint Acked, byte[] More)
{
    public static Ack Of(uint acked) => new(acked, Array.Empty<byte>());

    /// <summary>A PING's: the server's clock (Unix ms), as WELCOME's - the controller's own drifts in a long session.</summary>
    public static Ack Clock(uint acked, DateTimeOffset now) => new(acked, new WireWriter().U64((ulong)now.ToUnixTimeMilliseconds()).ToArray());

    public static Ack Status(uint acked, StartStatus status) => new(acked, new[] { (byte)status });

    public static Ack Result(uint acked, DoneResult result) => new(acked, new[] { (byte)result });

    public static Ack Chunk(uint acked, byte transfer, ushort next) => new(acked, new WireWriter().U8(transfer).U16(next).ToArray());

    public static Ack Wishes(uint acked, ValueList wishes)
    {
        WireWriter w = new WireWriter();
        wishes.Write(w);
        return new Ack(acked, w.ToArray());
    }

    public void Write(WireWriter w) => w.U32(Acked).Bytes(More);

    public static Ack Read(WireReader r) => new(r.U32(), r.Rest());

    public WireReader ReadMore() => new WireReader(More);
}
