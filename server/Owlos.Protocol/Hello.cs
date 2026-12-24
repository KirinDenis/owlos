namespace Owlos.Protocol;

/// <summary>HELLO's sealed part (docs/PROTOCOL.md 5): who the controller is now.</summary>
public sealed record Hello(uint Boot, uint Count, string Chip, string Firmware, string Board, byte[] Mac, byte Reset,
                           uint Wiring, uint Declared, ushort Mtu)
{
    public void Write(WireWriter w)
    {
        if (Mac.Length != 6)
        {
            throw new ArgumentException("A MAC is 6 bytes.", nameof(Mac));
        }

        w.U32(Boot).U32(Count).Str8(Chip).Str8(Firmware).Str8(Board).Bytes(Mac).U8(Reset).U32(Wiring).U32(Declared).U16(Mtu);
    }

    public static Hello Read(WireReader r) =>
        new(r.U32(), r.U32(), r.Str8(), r.Str8(), r.Str8(), r.Bytes(6), r.U8(), r.U32(), r.U32(), r.U16());
}
