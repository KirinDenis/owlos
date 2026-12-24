using SkiaSharp;

namespace Owlos.Render;

/// <summary>
/// The colours of a screen, one meaning each as in the panel (its dark
/// theme): the background, a tile, the letters, the quieter letters (labels,
/// a value whose controller is offline), the grid and tracks, the series.
/// A one-colour display has two: dark and lit.
/// </summary>
internal sealed class Ink
{
    public required SKColor Back { get; init; }
    public required SKColor Tile { get; init; }
    public required SKColor Text { get; init; }
    public required SKColor Muted { get; init; }
    public required SKColor Grid { get; init; }
    public required SKColor Series { get; init; }

    /// <summary>The series' lowest-to-highest band behind its line.</summary>
    public required SKColor Band { get; init; }

    public required bool Mono { get; init; }

    public static readonly Ink Colour = new Ink
    {
        Back = new SKColor(0x0b, 0x0d, 0x10),
        Tile = new SKColor(0x1b, 0x1f, 0x24),
        Text = new SKColor(0xe9, 0xec, 0xef),
        Muted = new SKColor(0x9a, 0xa1, 0xa8),
        Grid = new SKColor(0x34, 0x3a, 0x40),
        Series = new SKColor(0x33, 0x8c, 0xed),
        Band = new SKColor(0x33, 0x8c, 0xed, 0x3a),
        Mono = false,
    };

    public static readonly Ink OneColour = new Ink
    {
        Back = SKColors.Black,
        Tile = SKColors.Black,
        Text = SKColors.White,
        Muted = SKColors.White,
        Grid = SKColors.White,
        Series = SKColors.White,
        Band = SKColors.Transparent,
        Mono = true,
    };
}
