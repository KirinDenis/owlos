using System.Collections.Concurrent;
using System.Reflection;
using SkiaSharp;

namespace Owlos.Render;

/// <summary>
/// The screens' lettering (server/fonts): DejaVu Sans Condensed, Book and Bold, the faces OWLOS Flight Radar draws
/// its figures and its paper in. Built into this library and loaded once, so every server draws the same letters
/// whatever fonts its system has. Its figures are of one width with a plain 0, its letters cover the Latin, Greek and
/// Cyrillic alphabets; a letter it lacks (Chinese, say) is drawn in a font of the server's own system when it has one
/// that holds it (Letters asks for it here).
/// </summary>
internal static class ScreenFonts
{
    public static readonly SKTypeface Book = Load("DejaVuSansCondensed.ttf");
    public static readonly SKTypeface Bold = Load("DejaVuSansCondensed-Bold.ttf");

    private static readonly ConcurrentDictionary<int, SKTypeface?> Others = new ConcurrentDictionary<int, SKTypeface?>();

    /// <summary>A face of the system's own that holds the character, or null when the system has none.</summary>
    public static SKTypeface? Other(int character) => Others.GetOrAdd(character, Find);

    private static SKTypeface? Find(int character)
    {
        SKTypeface? face = SKFontManager.Default.MatchCharacter(character);
        if (face is null)
        {
            return null;
        }

        using SKFont probe = new SKFont(face);
        return probe.ContainsGlyph(character) ? face : null;
    }

    private static SKTypeface Load(string file)
    {
        Assembly library = typeof(ScreenFonts).Assembly;
        using Stream stream = library.GetManifestResourceStream("Owlos.Render." + file)
                              ?? throw new InvalidOperationException($"The font {file} is not built into Owlos.Render.");
        using SKData data = SKData.Create(stream);
        return SKTypeface.FromData(data) ?? throw new InvalidOperationException($"The font {file} does not load.");
    }
}
