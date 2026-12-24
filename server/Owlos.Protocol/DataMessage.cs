namespace Owlos.Protocol;

/// <summary>DATA (docs/PROTOCOL.md 5): one chunk of a transfer.</summary>
public sealed record DataMessage(byte Transfer, ushort Index, byte[] Bytes)
{
    public void Write(WireWriter w) => w.U8(Transfer).U16(Index).Bytes(Bytes);

    public static DataMessage Read(WireReader r) => new(r.U8(), r.U16(), r.Rest());
}
