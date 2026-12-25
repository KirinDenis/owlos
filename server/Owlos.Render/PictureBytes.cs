using System.Text;
using Owlos.Application;
using Owlos.Protocol;

namespace Owlos.Render;

/// <summary>
/// A picture as owlscreen reads it (server/native/owlscreen.c, where its bytes are laid out): the display, the
/// dashboard's name and the link, then each tile with its words and its history. The tiles' words are the
/// server's own (ValueWords), so the C only lays them out, as it does on a controller.
/// </summary>
internal static class PictureBytes
{
    public const byte Version = 1;

    /// <summary>The most steps of a history the C keeps (owl_screen's OWL_SERIES_MAX): the newest of them.</summary>
    public const int MaxSteps = 160;

    /// <summary>The C's picture is drawn in the house palette until a display has one of its own.</summary>
    private const byte Arctic = 0;

    public static byte[] Of(ScreenPicture picture)
    {
        WireWriter w = new WireWriter();
        byte flags = (byte)((picture.Round ? 1 : 0) | (picture.Mono ? 2 : 0) | 4);
        w.U8(Version).U16((ushort)picture.Width).U16((ushort)picture.Height).U8(flags).U8(Arctic);
        w.U8(Byte(picture.Columns)).U8(Byte(picture.Rows));
        w.U64((ulong)LocalSeconds(picture.Local)).I32(picture.Offset);
        w.U8(picture.Online ? (byte)1 : (byte)2).Str8(Words(picture.Name));
        // what the C holds; a display is given no dashboard of more (SetScreen, SaveDashboard): one kept from before is cut here
        int count = Math.Min(picture.Tiles.Count, BuiltScreens.MaxTiles);
        w.U8((byte)count);
        for (int i = 0; i < count; i++)
        {
            Tile(w, picture.Tiles[i]);
        }

        return w.ToArray();
    }

    private static void Tile(WireWriter w, PictureTile t)
    {
        sbyte on = t.On is { } state ? (sbyte)(state ? 1 : 0) : (sbyte)-1;
        byte flags = (byte)((t.Number is not null ? 1 : 0) | (t.Bool ? 2 : 0));
        w.U8(BuiltScreens.KindByte(t.Kind)).U8(Byte(t.X)).U8(Byte(t.Y)).U8(Byte(t.W)).U8(Byte(t.H));
        w.U8((byte)t.Look).I8(on).U8(flags);
        w.F32((float)(t.Number ?? 0)).F32((float)t.Min).F32((float)t.Max);
        w.Str8(Words(t.Label)).Str8(Words(t.Value)).Str8(Words(t.Unit)).Str8(Words(t.UnitCode));
        w.Str8(Words(t.Foot)).Str8(Words(t.Note)).Str8(Words(t.Span));
        int span = (int)Math.Clamp((t.To - t.From).TotalSeconds, 0, int.MaxValue);
        IReadOnlyList<SeriesPoint> steps = t.Series;
        int skip = Math.Max(0, steps.Count - MaxSteps);
        w.I32(span).U16((ushort)(steps.Count - skip));
        for (int i = skip; i < steps.Count; i++)
        {
            SeriesPoint p = steps[i];
            int at = (int)Math.Clamp((p.At - t.From).TotalSeconds, int.MinValue, int.MaxValue);
            w.I32(at).F32((float)p.Avg).F32((float)p.Min).F32((float)p.Max);
        }
    }

    /// <summary>Seconds since 1970 on the display's own clock, as owl_screen's local_now.</summary>
    private static long LocalSeconds(DateTime local) => (local - DateTime.UnixEpoch).Ticks / TimeSpan.TicksPerSecond;

    /// <summary>The words as a str8 holds them: at most 255 bytes of UTF-8, cut at a letter.</summary>
    private static string Words(string words) => Encoding.UTF8.GetByteCount(words) <= 255 ? words : BuiltScreens.Cut(words, 255);

    private static byte Byte(int value) => (byte)Math.Clamp(value, 0, 255);
}
