using Owlos.Application;
using Owlos.Domain;
using SkiaSharp;

namespace Owlos.Render;

/// <summary>
/// Lays a dashboard out on a display, as the browser's full-screen view does:
/// its grid of columns and rows fills the screen, a small gap around and
/// between the tiles, each tile drawn in its cells (TileArt), all of them
/// with the same small words and padding (TileSizes). A round display keeps
/// the grid in the square inside its circle, but a screen of one tile (the
/// clock, a single gauge) takes nearly the whole face.
/// </summary>
internal sealed class ScreenArt
{
    private readonly SKCanvas _c;
    private readonly ScreenPicture _p;
    private readonly Ink _ink;

    public ScreenArt(SKCanvas canvas, ScreenPicture picture)
    {
        _c = canvas;
        _p = picture;
        _ink = picture.Mono ? Ink.OneColour : Ink.Colour;
    }

    public void Draw()
    {
        _c.Clear(_ink.Back);
        int columns = Math.Max(1, _p.Columns);
        int rows = Math.Max(1, _p.Rows);
        PictureTile? lone = _p.Tiles.Count == 1 && _p.Tiles[0].W >= columns && _p.Tiles[0].H >= rows ? _p.Tiles[0] : null;
        SKRect area = Area(lone);
        float gap = Gap();
        float cellWidth = (area.Width - gap * (columns - 1)) / columns;
        float cellHeight = (area.Height - gap * (rows - 1)) / rows;
        TileArt art = new TileArt(_c, _p, _ink, lone is not null, TileSizes.Of(cellWidth, cellHeight, _ink.Mono));
        foreach (PictureTile t in _p.Tiles)
        {
            float left = area.Left + t.X * (cellWidth + gap);
            float top = area.Top + t.Y * (cellHeight + gap);
            SKRect r = new SKRect(MathF.Round(left), MathF.Round(top), MathF.Round(left + t.W * cellWidth + (t.W - 1) * gap),
                                  MathF.Round(top + t.H * cellHeight + (t.H - 1) * gap));
            if (r.Width < 4 || r.Height < 4)
            {
                continue;
            }

            _c.Save();
            _c.ClipRect(r);
            art.Draw(t, r);
            _c.Restore();
        }

        if (_p.Round)
        {
            // Nothing past the glass: the corners stay dark.
            using SKPathBuilder shape = new SKPathBuilder { FillType = SKPathFillType.EvenOdd };
            shape.AddRect(new SKRect(0, 0, _p.Width, _p.Height), SKPathDirection.Clockwise);
            shape.AddOval(new SKRect(0, 0, _p.Width, _p.Height), SKPathDirection.Clockwise);
            using SKPath outside = shape.Detach();
            using SKPaint dark = new SKPaint { Color = _ink.Back, IsAntialias = !_ink.Mono };
            _c.DrawPath(outside, dark);
        }
    }

    private float Gap() => _ink.Mono ? 2 : Math.Max(2, MathF.Round(Math.Min(_p.Width, _p.Height) * 0.0125f));

    /// <summary>
    /// Where the grid goes. On a round display the square inside the circle;
    /// one tile alone takes a larger square, its corners past the glass, as it
    /// keeps its words on the middle line - but a graph, whose axes reach the
    /// corners, keeps to the square inside.
    /// </summary>
    private SKRect Area(PictureTile? lone)
    {
        float side = Math.Min(_p.Width, _p.Height);
        if (_p.Round)
        {
            float inside = lone is not null && lone.Kind != TileKind.Graph ? side * 0.8f : MathF.Floor(side / MathF.Sqrt(2));
            float x = (_p.Width - inside) / 2;
            float y = (_p.Height - inside) / 2;
            return new SKRect(x, y, x + inside, y + inside);
        }

        float margin = Gap();
        return new SKRect(margin, margin, _p.Width - margin, _p.Height - margin);
    }
}
