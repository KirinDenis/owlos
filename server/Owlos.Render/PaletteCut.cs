namespace Owlos.Render;

/// <summary>
/// A picture's colours brought down to the 255 a frame's palette holds: the
/// commonest colours are kept, and each other one becomes the nearest of
/// them. A screen's own inks - its background, tiles, letters, line - are
/// the commonest by far; what is lost are a few of the shades at the edges
/// of letters, each now the shade next to it.
/// </summary>
public static class PaletteCut
{
    /// <summary>The palette (commonest first) and each pixel's index in it.</summary>
    public static (ushort[] Palette, byte[] Indices) Of(ushort[] pixels)
    {
        int[] counts = new int[65536];
        foreach (ushort p in pixels)
        {
            counts[p]++;
        }

        List<ushort> colours = new List<ushort>();
        for (int c = 0; c < counts.Length; c++)
        {
            if (counts[c] > 0)
            {
                colours.Add((ushort)c);
            }
        }

        // The commonest first; the same picture always makes the same palette.
        colours.Sort((a, b) => counts[a] != counts[b] ? counts[b].CompareTo(counts[a]) : a.CompareTo(b));
        ushort[] palette = colours.Take(FrameCodec.MaxColours).ToArray();
        if (palette.Length == 0)
        {
            palette = new ushort[] { 0 };
        }

        int[] index = new int[65536];
        for (int i = 0; i < palette.Length; i++)
        {
            index[palette[i]] = i;
        }

        for (int i = palette.Length; i < colours.Count; i++)
        {
            index[colours[i]] = Nearest(palette, colours[i]);
        }

        byte[] indices = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            indices[i] = (byte)index[pixels[i]];
        }

        return (palette, indices);
    }

    /// <summary>The palette's colour nearest this one, green weighed most as the eye does.</summary>
    private static int Nearest(ushort[] palette, ushort colour)
    {
        (byte r, byte g, byte b) = Rgb565.Rgb(colour);
        int best = 0;
        long bestDistance = long.MaxValue;
        for (int i = 0; i < palette.Length; i++)
        {
            (byte pr, byte pg, byte pb) = Rgb565.Rgb(palette[i]);
            long dr = r - pr;
            long dg = g - pg;
            long db = b - pb;
            long distance = 2 * dr * dr + 4 * dg * dg + 3 * db * db;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best;
    }
}
