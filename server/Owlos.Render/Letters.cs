using System.Text;
using SkiaSharp;

namespace Owlos.Render;

/// <summary>
/// Text on a screen: fonts at a size, a text cut to a width, the largest size
/// that fits.
///
/// Every figure stands in a cell as wide as the widest figure, so a value or
/// the clock keeps its width, its size and its place while its figures
/// change. A letter the face lacks is drawn in a face of the system's own
/// that holds it (ScreenFonts.Other). Measure with Width, never with the
/// font's own MeasureText: Width is how Draw sets the text down.
/// </summary>
internal static class Letters
{
    public const string Ellipsis = "\u2026";

    /// <summary>
    /// The face at a size. On a colour display letters are drawn smooth, placed to a fraction of a pixel. On a
    /// one-colour display they are drawn hard, fitted to whole pixels by the face's own hints and each set down on a
    /// whole pixel, so a letter comes out the same wherever it stands. Drawn smooth and cut at half brightness, a
    /// letter changed with the fraction of a pixel it fell on, and at 8 to 10 pixels an e filled in to an o. The
    /// width stays the smooth one (linear metrics), so a text takes the same room on both.
    /// </summary>
    public static SKFont Font(SKTypeface face, float size, bool mono)
    {
        return new SKFont(face, size)
        {
            Edging = mono ? SKFontEdging.Alias : SKFontEdging.Antialias,
            Subpixel = !mono,
            Hinting = mono ? SKFontHinting.Full : SKFontHinting.Slight,
            LinearMetrics = true,
        };
    }

    /// <summary>Another face drawn as the font draws: at its size, smooth or hard as it is.</summary>
    private static SKFont Like(SKFont f, SKTypeface face)
    {
        return new SKFont(face, f.Size)
        {
            Edging = f.Edging,
            Subpixel = f.Subpixel,
            Hinting = f.Hinting,
            LinearMetrics = f.LinearMetrics,
        };
    }

    /// <summary>The height of a capital (and of a figure) above the baseline.</summary>
    public static float Cap(SKFont f) => f.Metrics.CapHeight > 0 ? f.Metrics.CapHeight : f.Size * 0.7f;

    /// <summary>How far letters reach below the baseline.</summary>
    public static float Descent(SKFont f) => f.Metrics.Descent > 0 ? f.Metrics.Descent : f.Size * 0.23f;

    /// <summary>The width of the text as Draw sets it down.</summary>
    public static float Width(SKFont f, string text)
    {
        float width = 0;
        foreach (Piece piece in Pieces(f, text))
        {
            width += piece.Advance;
        }

        return width;
    }

    /// <summary>The text, cut at the end with an ellipsis when it is wider than the width.</summary>
    public static string Cut(SKFont f, string text, float width)
    {
        if (width <= 0 || text.Length == 0)
        {
            return "";
        }

        if (Width(f, text) <= width)
        {
            return text;
        }

        int keep = text.Length - 1;
        while (keep > 0 && Width(f, text[..keep].TrimEnd() + Ellipsis) > width)
        {
            keep--;
        }

        if (keep > 0 && char.IsHighSurrogate(text[keep - 1]))
        {
            keep--;
        }

        return keep == 0 ? "" : text[..keep].TrimEnd() + Ellipsis;
    }

    /// <summary>The words in lines no wider than the width, `most` lines at most: the last is cut with an ellipsis when words are left over.</summary>
    public static IReadOnlyList<string> Wrap(SKFont f, string text, float width, int most)
    {
        List<string> lines = new List<string>();
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string line = "";
        for (int i = 0; i < words.Length; i++)
        {
            string longer = line.Length == 0 ? words[i] : line + " " + words[i];
            if (line.Length == 0 || Width(f, longer) <= width)
            {
                line = longer;
                continue;
            }

            if (lines.Count == most - 1)
            {
                lines.Add(Cut(f, line + " " + string.Join(' ', words[i..]), width));
                return lines;
            }

            lines.Add(line);
            line = words[i];
        }

        if (line.Length > 0)
        {
            lines.Add(Cut(f, line, width));
        }

        return lines;
    }

    /// <summary>The size at which the text is that wide, no more than max.</summary>
    public static float FitWidth(SKTypeface face, string text, float width, float max)
    {
        using SKFont unit = Font(face, 100, false);
        float wide = Width(unit, text);
        if (wide <= 0)
        {
            return max;
        }

        return Math.Min(max, width / wide * 100);
    }

    public static void Draw(SKCanvas c, string text, float x, float baseline, SKFont f, SKColor colour, SKTextAlign align = SKTextAlign.Left)
    {
        if (text.Length == 0)
        {
            return;
        }

        List<Piece> pieces = Pieces(f, text);
        float width = 0;
        foreach (Piece piece in pieces)
        {
            width += piece.Advance;
        }

        float left = align switch
        {
            SKTextAlign.Center => x - width / 2,
            SKTextAlign.Right => x - width,
            _ => x,
        };
        float y = MathF.Round(baseline);
        using SKPaint paint = new SKPaint { Color = colour, IsAntialias = f.Edging != SKFontEdging.Alias };
        foreach (Piece piece in pieces)
        {
            if (piece.Face == f.Typeface)
            {
                c.DrawText(piece.Text, left + piece.Inset, y, SKTextAlign.Left, f, paint);
            }
            else
            {
                using SKFont other = Like(f, piece.Face);
                c.DrawText(piece.Text, left + piece.Inset, y, SKTextAlign.Left, other, paint);
            }

            left += piece.Advance;
        }
    }

    /// <summary>A part of a text set down at once: one figure in its cell, or a run of other letters of one face.</summary>
    private readonly record struct Piece(string Text, SKTypeface Face, float Advance, float Inset);

    private static List<Piece> Pieces(SKFont f, string text)
    {
        List<Piece> pieces = new List<Piece>();
        float cell = FigureCell(f);
        StringBuilder run = new StringBuilder();
        SKTypeface runFace = f.Typeface;
        foreach (Rune letter in text.EnumerateRunes())
        {
            bool figure = letter.Value >= '0' && letter.Value <= '9';
            SKTypeface face = figure || f.ContainsGlyph(letter.Value) ? f.Typeface : ScreenFonts.Other(letter.Value) ?? f.Typeface;
            if (run.Length > 0 && (figure || face != runFace))
            {
                pieces.Add(Run(f, run.ToString(), runFace));
                run.Clear();
            }

            if (figure)
            {
                string one = letter.ToString();
                pieces.Add(new Piece(one, f.Typeface, cell, (cell - f.MeasureText(one)) / 2));
                continue;
            }

            runFace = face;
            run.Append(letter.ToString());
        }

        if (run.Length > 0)
        {
            pieces.Add(Run(f, run.ToString(), runFace));
        }

        return pieces;
    }

    private static Piece Run(SKFont f, string text, SKTypeface face)
    {
        if (face == f.Typeface)
        {
            return new Piece(text, face, f.MeasureText(text), 0);
        }

        using SKFont other = Like(f, face);
        return new Piece(text, face, other.MeasureText(text), 0);
    }

    /// <summary>The width of a figure's cell: the widest figure's own.</summary>
    private static float FigureCell(SKFont f)
    {
        float widest = 0;
        for (char figure = '0'; figure <= '9'; figure++)
        {
            widest = Math.Max(widest, f.MeasureText(figure.ToString()));
        }

        return widest;
    }
}
