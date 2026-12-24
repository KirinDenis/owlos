namespace Owlos.Protocol;

/// <summary>
/// HELLO's sealed part (docs/PROTOCOL.md 5): who the controller is now, and
/// Screens - the displays its firmware was built to draw itself, each with its
/// layout's key (docs/PROTOCOL.md 8). A controller with none sends none: the
/// HELLO of a firmware before them.
/// </summary>
public sealed record Hello(uint Boot, uint Count, string Chip, string Firmware, string Board, byte[] Mac, byte Reset,
                           uint Wiring, uint Declared, ushort Mtu, IReadOnlyList<BuiltScreen>? Screens = null)
{
    /// <summary>The displays it draws itself; none for a firmware built with no screen.</summary>
    public IReadOnlyList<BuiltScreen> Built => Screens ?? Array.Empty<BuiltScreen>();

    public void Write(WireWriter w)
    {
        if (Mac.Length != 6)
        {
            throw new ArgumentException("A MAC is 6 bytes.", nameof(Mac));
        }

        w.U32(Boot).U32(Count).Str8(Chip).Str8(Firmware).Str8(Board).Bytes(Mac).U8(Reset).U32(Wiring).U32(Declared).U16(Mtu);
        if (Built.Count > 0)
        {
            w.U8((byte)Built.Count);
            foreach (BuiltScreen s in Built)
            {
                w.Str8(s.Device).U32(s.Key);
            }
        }
    }

    public static Hello Read(WireReader r)
    {
        uint boot = r.U32();
        uint count = r.U32();
        string chip = r.Str8();
        string firmware = r.Str8();
        string board = r.Str8();
        byte[] mac = r.Bytes(6);
        byte reset = r.U8();
        uint wiring = r.U32();
        uint declared = r.U32();
        ushort mtu = r.U16();
        List<BuiltScreen>? screens = null;
        if (!r.AtEnd)
        {
            int n = r.U8();
            screens = new List<BuiltScreen>(n);
            for (int i = 0; i < n; i++)
            {
                screens.Add(new BuiltScreen(r.Str8(), r.U32()));
            }
        }

        return new Hello(boot, count, chip, firmware, board, mac, reset, wiring, declared, mtu, screens);
    }
}
