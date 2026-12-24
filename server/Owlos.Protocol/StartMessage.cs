namespace Owlos.Protocol;

/// <summary>START (docs/PROTOCOL.md 5): a transfer of Size bytes in Chunks DATA of Chunk bytes, checked by Crc at its DONE.</summary>
public sealed record StartMessage(byte Transfer, TransferKind Kind, byte Device, uint Size, uint Crc, ushort Chunk, ushort Chunks)
{
    public void Write(WireWriter w) => w.U8(Transfer).U8((byte)Kind).U8(Device).U32(Size).U32(Crc).U16(Chunk).U16(Chunks);

    public static StartMessage Read(WireReader r)
    {
        byte transfer = r.U8();
        byte kind = r.U8();
        if (kind < (byte)TransferKind.Wiring || kind > (byte)TransferKind.Histories)
        {
            throw new ProtocolException($"No transfer kind {kind}.");
        }

        return new StartMessage(transfer, (TransferKind)kind, r.U8(), r.U32(), r.U32(), r.U16(), r.U16());
    }
}
