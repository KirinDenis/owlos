using Owlos.Protocol;

namespace Owlos.FakeBoard;

/// <summary>
/// A screen the board's firmware was built with (docs/PROTOCOL.md 8): it
/// draws that display itself. Device is the display's id in the wiring, Key
/// the CRC32 of the layout built in, Settings the first settings it runs -
/// the server's ScreenBuild, as a firmware's build holds it.
/// </summary>
public sealed record BoardScreen(string Device, uint Key, byte[] Settings)
{
    /// <summary>A screen as a build holds it (GET /api/things/{id}/screens/{device}/built.bin): its layout, then its settings.</summary>
    public static BoardScreen FromBlob(byte[] blob)
    {
        WireReader r = new WireReader(blob);
        r.U8();
        string device = r.Str8();
        r.U8();
        r.U8();
        int tiles = r.U8();
        int layout = blob.Length - r.Left + tiles * 5;      // what was read, and each tile's kind and place
        if (layout > blob.Length)
        {
            throw new ProtocolException("A screen's layout is cut short.");
        }

        return new BoardScreen(device, Crc32.Of(blob[..layout]), blob[layout..]);
    }
}
