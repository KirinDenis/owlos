namespace Owlos.Protocol;

/// <summary>
/// START (docs/PROTOCOL.md 5): a transfer of Size bytes in Chunks DATA of Chunk bytes, checked by Crc at its DONE. A
/// firmware's (docs/PROTOCOL.md 12) carries the key that signed it - 65 bytes, 0x04 and X and Y of P-256 - and its
/// signature, r and s of 32 bytes each.
/// </summary>
public sealed record StartMessage(byte Transfer, TransferKind Kind, byte Device, uint Size, uint Crc, ushort Chunk, ushort Chunks,
                                  byte[]? Key = null, byte[]? Signature = null)
{
    public const int KeyBytes = 65;
    public const int SignatureBytes = 64;

    public void Write(WireWriter w)
    {
        w.U8(Transfer).U8((byte)Kind).U8(Device).U32(Size).U32(Crc).U16(Chunk).U16(Chunks);
        if (Kind == TransferKind.Firmware)
        {
            if (Key is null || Key.Length != KeyBytes || Signature is null || Signature.Length != SignatureBytes)
            {
                throw new ArgumentException($"A firmware's START carries its key, {KeyBytes} bytes, and its signature, {SignatureBytes}.");
            }

            w.Bytes(Key).Bytes(Signature);
        }
    }

    public static StartMessage Read(WireReader r)
    {
        byte transfer = r.U8();
        byte kind = r.U8();
        if (kind < (byte)TransferKind.Wiring || kind > (byte)TransferKind.Firmware)
        {
            throw new ProtocolException($"No transfer kind {kind}.");
        }

        StartMessage start = new StartMessage(transfer, (TransferKind)kind, r.U8(), r.U32(), r.U32(), r.U16(), r.U16());
        if (start.Kind == TransferKind.Firmware)
        {
            start = start with { Key = r.Bytes(KeyBytes), Signature = r.Bytes(SignatureBytes) };
        }

        return start;
    }
}
