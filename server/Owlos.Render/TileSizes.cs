namespace Owlos.Render;

/// <summary>
/// The sizes all the tiles of one screen share, from the size of one cell of
/// its grid: the small words (labels, feet, the marks of a graph), the
/// padding, the corners. A screen reads as one design when they stay the same
/// from tile to tile, as the dashboard in the browser has one size of label.
/// </summary>
internal sealed record TileSizes(float Label, float Pad, float Radius)
{
    public static TileSizes Of(float cellWidth, float cellHeight, bool mono)
    {
        float side = Math.Min(cellWidth, cellHeight);
        float label = Math.Clamp(MathF.Round(Math.Min(cellHeight * 0.13f, cellWidth * 0.09f)), 8, 18);
        float pad = mono ? Math.Clamp(MathF.Round(side * 0.05f), 1, 5) : Math.Clamp(MathF.Round(side * 0.08f), 3, 14);
        float radius = Math.Clamp(MathF.Round(side * 0.06f), 2, 10);
        return new TileSizes(label, pad, radius);
    }
}
