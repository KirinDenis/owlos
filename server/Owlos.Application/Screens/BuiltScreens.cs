using System.Globalization;
using System.Text;
using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>
/// A screen a controller draws itself (docs/ARCHITECTURE.md 11.2, 11.4;
/// docs/PROTOCOL.md 8). Its layout is built into the firmware: the grid and
/// each tile's kind and place, whose CRC32 is the screen's key. Its settings
/// are sent as the wiring is: the dashboard's name, each tile's title, the
/// value it shows, a gauge's ends and a graph's span, and the display's clock. A build holds
/// each screen as one blob - its layout and its first settings - in a C
/// header (Header), which the firmware takes in place of its own empty one.
/// </summary>
public static class BuiltScreens
{
    public const byte Version = 1;

    /// <summary>The most tiles a controller lays out (owl_screen's OWL_SCREEN_TILES).</summary>
    public const int MaxTiles = 24;

    /// <summary>The longest title a controller keeps, in bytes of UTF-8: a longer one is cut at a letter.</summary>
    public const int MaxTitle = 63;

    /// <summary>The most bytes of settings a controller takes in one transfer.</summary>
    public const int MaxSettings = 4096;

    /// <summary>The longest device id or value name a controller keeps (the wiring's ids are at most 32).</summary>
    public const int MaxId = 32;

    /// <summary>The most screens one firmware holds (owl_link's OWL_MAX_DISPLAYS).</summary>
    public const int MaxScreens = 4;

    /// <summary>The most bytes of a screen's values (docs/PROTOCOL.md 8.2) a controller takes in one transfer.</summary>
    public const int MaxValues = 8192;

    /// <summary>The most bytes of a screen's histories (8.3): a screen whose steps would be more gets fewer, longer ones.</summary>
    public const int MaxHistories = 16384;

    /// <summary>The most steps a history is cut into (owl_screen's OWL_SERIES_MAX).</summary>
    public const int MaxSteps = 160;

    /// <summary>A layout a controller can draw: one to MaxTiles tiles, on a grid of at most 255 by 255.</summary>
    public static bool Fits(int columns, int rows, IReadOnlyList<PictureTile> tiles) =>
        tiles.Count is > 0 and <= MaxTiles && columns is > 0 and <= 255 && rows is > 0 and <= 255;

    /// <summary>A tile's kind as the layout's byte says it: its place in TileKind.All, as owl_screen's owl_tile_kind.</summary>
    public static byte KindByte(string kind)
    {
        int i = 0;
        foreach (string k in TileKind.All)
        {
            if (k == kind)
            {
                return (byte)i;
            }

            i++;
        }

        throw new ArgumentException($"No tile kind {kind}.", nameof(kind));
    }

    /// <summary>The layout's bytes: the display's id, the grid, each tile's kind and place, in the dashboard's order.</summary>
    public static byte[] Layout(string device, int columns, int rows, IReadOnlyList<PictureTile> tiles)
    {
        if (!Fits(columns, rows, tiles))
        {
            throw new ArgumentException("A controller cannot lay out this screen.", nameof(tiles));
        }

        WireWriter w = new WireWriter();
        w.U8(Version).Str8(device).U8((byte)columns).U8((byte)rows).U8((byte)tiles.Count);
        foreach (PictureTile t in tiles)
        {
            w.U8(KindByte(t.Kind)).U8(Byte(t.X)).U8(Byte(t.Y)).U8(Byte(t.W)).U8(Byte(t.H));
        }

        return w.ToArray();
    }

    /// <summary>The screen's key: the CRC32 of its layout's bytes.</summary>
    public static uint Key(byte[] layout) => Crc32.Of(layout);

    /// <summary>
    /// The settings' bytes for the layout of this key: the clock, the dashboard's name (at the top of the screen),
    /// then each tile's, as many as the layout's.
    /// </summary>
    public static byte[] Settings(uint key, ZoneClock clock, string name, IReadOnlyList<TileSetting> tiles)
    {
        WireWriter w = new WireWriter();
        w.U8(Version).U32(key).I32(clock.Offset).U64((ulong)Math.Max(0, clock.Change)).I32(clock.After).Str8(Cut(name, MaxTitle));
        w.U8((byte)tiles.Count);
        foreach (TileSetting t in tiles)
        {
            bool own = t.Source == TileSource.Own;
            w.Str8(Cut(t.Title, MaxTitle)).U8(t.Source).Str8(own ? Cut(t.Device, MaxId) : "").Str8(own ? Cut(t.Name, MaxId) : "");
            w.F32(t.Min).F32(t.Max).U16(t.Hours);
        }

        return w.ToArray();
    }

    /// <summary>
    /// The values of other controllers on a screen (docs/PROTOCOL.md 8.2), for the settings of this CRC: each value by its type, as a
    /// REPORT carries it - a value its type's bytes cannot hold goes as its text - and, of an offline controller's, when it came.
    /// </summary>
    public static byte[] Values(uint settingsCrc, IReadOnlyList<OtherValue> values)
    {
        int count = Math.Min(values.Count, MaxTiles);
        WireWriter w = new WireWriter();
        w.U8(Version).U32(settingsCrc).U8((byte)count);
        for (int i = 0; i < count; i++)
        {
            OtherValue v = values[i];
            ValueKind kind = (ValueKind)(byte)v.Type;
            WireValue value = WireValue.OfText(Cut(v.Value, 255));
            if (kind != ValueKind.Text && WireValue.FromInvariant(kind, v.Value) is { } typed)
            {
                value = typed;
            }

            w.U8(Byte(v.Tile)).U8(v.State).U8((byte)value.Kind).Str8(Cut(v.Name, MaxId)).Str8(Cut(v.Unit, MaxId));
            value.Write(w);
            w.U64(v.State == OtherState.Offline ? UnixMs(v.At) : 0);
        }

        return w.ToArray();
    }

    /// <summary>The histories on a screen (docs/PROTOCOL.md 8.3), for the settings of this CRC: each one's whole steps, oldest first.</summary>
    public static byte[] Histories(uint settingsCrc, IReadOnlyList<TileHistory> histories)
    {
        int count = Math.Min(histories.Count, MaxTiles);
        WireWriter w = new WireWriter();
        w.U8(Version).U32(settingsCrc).U8((byte)count);
        for (int i = 0; i < count; i++)
        {
            TileHistory h = histories[i];
            int steps = Math.Clamp(h.Steps, 1, MaxSteps);
            List<ReadingStep> points = h.Points.Where(p => p.Step >= 0 && p.Step < steps).OrderBy(p => p.Step).ToList();
            w.U8(Byte(h.Tile)).U8(h.Bool ? (byte)1 : (byte)0).U32((uint)Math.Max(0, h.Span)).U8((byte)steps).U64(UnixMs(h.End));
            w.U8((byte)points.Count);
            foreach (ReadingStep p in points)
            {
                w.U8((byte)p.Step).F32((float)p.Avg).F32((float)p.Min).F32((float)p.Max);
            }
        }

        return w.ToArray();
    }

    /// <summary>What a build holds of a screen: its layout, then its first settings.</summary>
    public static byte[] Blob(ScreenBuild build)
    {
        byte[] blob = new byte[build.Layout.Length + build.Settings.Length];
        build.Layout.CopyTo(blob, 0);
        build.Settings.CopyTo(blob, build.Layout.Length);
        return blob;
    }

    /// <summary>
    /// The C header of a firmware's screens (firmware/main/built/built_screens.h is the one of none): each
    /// screen's blob as bytes, for the firmware to read at its start. Generated: never edited by hand.
    /// </summary>
    public static string Header(IReadOnlyList<ScreenBuild> screens)
    {
        if (screens.Count > MaxScreens)
        {
            throw new ArgumentException($"A firmware holds {MaxScreens} screens at most.", nameof(screens));
        }

        StringBuilder c = new StringBuilder();
        c.Append("/* The screens built into this firmware (docs/ARCHITECTURE.md 11.4, docs/PROTOCOL.md 8): each one's\n");
        c.Append(" * layout and first settings, as the OWLOS server wrote them. Generated: never edit it by hand. */\n");
        c.Append("#pragma once\n#include <stdint.h>\n\n");
        c.Append("#define OWL_BUILT_SCREENS ").Append(screens.Count.ToString(CultureInfo.InvariantCulture)).Append("\n\n");
        for (int i = 0; i < screens.Count; i++)
        {
            byte[] blob = Blob(screens[i]);
            c.Append("/* key ").Append(screens[i].Key.ToString("x8", CultureInfo.InvariantCulture)).Append(", ")
                .Append(blob.Length.ToString(CultureInfo.InvariantCulture)).Append(" bytes */\n");
            c.Append("static const uint8_t OWL_BUILT_").Append(i.ToString(CultureInfo.InvariantCulture)).Append("[] = {\n");
            for (int at = 0; at < blob.Length; at += 16)
            {
                c.Append("   ");
                for (int j = at; j < Math.Min(blob.Length, at + 16); j++)
                {
                    c.Append(" 0x").Append(blob[j].ToString("x2", CultureInfo.InvariantCulture)).Append(',');
                }

                c.Append('\n');
            }

            c.Append("};\n\n");
        }

        if (screens.Count > 0)
        {
            c.Append("static const uint8_t *const OWL_BUILT[OWL_BUILT_SCREENS] = {");
            for (int i = 0; i < screens.Count; i++)
            {
                c.Append(i == 0 ? " " : ", ").Append("OWL_BUILT_").Append(i.ToString(CultureInfo.InvariantCulture));
            }

            c.Append(" };\nstatic const uint16_t OWL_BUILT_SIZE[OWL_BUILT_SCREENS] = {");
            for (int i = 0; i < screens.Count; i++)
            {
                c.Append(i == 0 ? " " : ", ").Append("sizeof OWL_BUILT_").Append(i.ToString(CultureInfo.InvariantCulture));
            }

            c.Append(" };\n");
        }

        return c.ToString();
    }

    /// <summary>The words cut to at most max bytes of UTF-8, at a letter: never half of one.</summary>
    public static string Cut(string words, int max)
    {
        if (Encoding.UTF8.GetByteCount(words) <= max)
        {
            return words;
        }

        StringBuilder kept = new StringBuilder();
        int bytes = 0;
        StringRuneEnumerator runes = words.EnumerateRunes();
        foreach (Rune r in runes)
        {
            int size = r.Utf8SequenceLength;
            if (bytes + size > max)
            {
                break;
            }

            kept.Append(r.ToString());
            bytes += size;
        }

        return kept.ToString();
    }

    private static byte Byte(int value) => (byte)Math.Clamp(value, 0, 255);

    private static ulong UnixMs(DateTimeOffset at) => (ulong)Math.Max(0, at.ToUnixTimeMilliseconds());
}
