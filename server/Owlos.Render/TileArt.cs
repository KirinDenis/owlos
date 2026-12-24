using System.Globalization;
using Owlos.Application;
using Owlos.Domain;
using SkiaSharp;

namespace Owlos.Render;

/// <summary>
/// Draws one tile of a screen in its rectangle, as the dashboard's tile looks
/// in the browser: the label small and quiet at the top (an offline value's
/// age on its right), then what the kind shows - a number big with its unit
/// and its day under it, a gauge, a graph with its axes, a switch, a text,
/// the clock - and a line of words at the foot. Sizes follow the tile, so the
/// same dashboard reads on a 480x320 panel and on a 128x64 OLED; what has no
/// room is left out (the foot first, then the day), never squeezed.
/// </summary>
internal sealed class TileArt
{
    private readonly SKCanvas _c;
    private readonly ScreenPicture _picture;
    private readonly Ink _ink;
    private readonly bool _alone;
    private readonly TileSizes _sizes;

    public TileArt(SKCanvas canvas, ScreenPicture picture, Ink ink, bool alone, TileSizes sizes)
    {
        _c = canvas;
        _picture = picture;
        _ink = ink;
        _alone = alone;
        _sizes = sizes;
    }

    private bool Mono => _ink.Mono;

    /// <summary>Quiet words at a size: a label, a note, a unit, a graph's numbers, the date. Bold on a one-colour display, as on paper.</summary>
    private SKFont Words(float size) => Letters.Font(Mono ? ScreenFonts.Bold : ScreenFonts.Book, size, Mono);

    /// <summary>What a tile is for, at a size: its value, the time, a switch's word, a title.</summary>
    private SKFont Strong(float size) => Letters.Font(ScreenFonts.Bold, size, Mono);

    /// <summary>One tile alone on a round display: its words on the middle line, as on a watch.</summary>
    private bool Centred => _alone && _picture.Round;

    private SKTextAlign Align => Centred ? SKTextAlign.Center : SKTextAlign.Left;

    public void Draw(PictureTile t, SKRect r)
    {
        bool surface = !Mono && t.Kind != TileKind.Text && !Centred;
        if (surface)
        {
            using SKPaint fill = new SKPaint { Color = _ink.Tile, IsAntialias = true };
            _c.DrawRoundRect(r, _sizes.Radius, _sizes.Radius, fill);
        }

        float pad = _sizes.Pad;
        SKRect inner = new SKRect(r.Left + pad, r.Top + pad, r.Right - pad, r.Bottom - pad);
        if (inner.Width < 4 || inner.Height < 4)
        {
            return;
        }

        float label = _sizes.Label;
        switch (t.Kind)
        {
            case TileKind.Clock:
                Clock(t, inner, label);
                break;
            case TileKind.Text:
                Text(t, inner, label);
                break;
            case TileKind.Gauge:
                Gauge(t, inner, label);
                break;
            case TileKind.Graph:
                Graph(t, inner, label);
                break;
            case TileKind.Switch when t.On is not null:
                Switch(t, inner, label);
                break;
            default:
                Value(t, inner, label);
                break;
        }
    }

    private SKColor ValueInk(PictureTile t) => t.Look == TileLook.Stale ? _ink.Muted : _ink.Text;

    // -- the parts every tile has ------------------------------------------------------------

    /// <summary>The label at the top, cut to fit; on its right an offline value's age, or `right` (a graph's span). Returns the top of the room under it.</summary>
    private float LabelLine(PictureTile t, SKRect inner, float size, string right)
    {
        string note = t.Note.Length > 0 ? t.Note : right;
        if (t.Label.Length == 0 && note.Length == 0)
        {
            return inner.Top;
        }

        using SKFont f = Words(size);
        float baseline = inner.Top + Letters.Cap(f);
        if (Centred)
        {
            string line = t.Label.Length > 0 && note.Length > 0 ? $"{t.Label} · {note}" : t.Label + note;
            Letters.Draw(_c, Letters.Cut(f, line, inner.Width), inner.MidX, baseline, f, _ink.Muted, SKTextAlign.Center);
            return baseline + Letters.Descent(f) + size * 0.15f;
        }

        float noteWidth = note.Length > 0 ? Letters.Width(f, note) + size * 0.6f : 0;
        if (noteWidth > inner.Width * 0.5f)
        {
            note = "";
            noteWidth = 0;
        }

        Letters.Draw(_c, Letters.Cut(f, t.Label, inner.Width - noteWidth), inner.Left, baseline, f, _ink.Muted);
        Letters.Draw(_c, note, inner.Right, baseline, f, _ink.Muted, SKTextAlign.Right);
        return baseline + Letters.Descent(f) + size * 0.15f;
    }

    /// <summary>A line of quiet words at the tile's foot.</summary>
    private void FootLine(string words, SKRect inner, float size)
    {
        using SKFont f = Words(size);
        Letters.Draw(_c, Letters.Cut(f, words, inner.Width), Centred ? inner.MidX : inner.Left, inner.Bottom - Letters.Descent(f), f, _ink.Muted, Align);
    }

    /// <summary>Quiet words right under the label: why a tile shows nothing.</summary>
    private void Why(string words, SKRect inner, float size, float top)
    {
        using SKFont f = Words(size);
        float step = size * 1.3f;
        int most = Math.Max(1, (int)((inner.Bottom - top - size * 0.3f) / step));
        float baseline = top + size * 0.3f + Letters.Cap(f);
        foreach (string line in Letters.Wrap(f, words, inner.Width, most))
        {
            Letters.Draw(_c, line, Centred ? inner.MidX : inner.Left, baseline, f, _ink.Muted, Align);
            baseline += step;
        }
    }

    private static bool IsNumber(string text) =>
        double.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out _);

    /// <summary>The value big - a number with its unit after it at half the size, or words a little smaller - as large as the room. Returns its baseline.</summary>
    private float BigValue(PictureTile t, float left, float top, float width, float height)
    {
        bool number = t.Unit.Length > 0 || IsNumber(t.Value);
        float size = height / 0.74f;
        if (!number)
        {
            size *= 0.72f;
        }

        float wide;
        using (SKFont hundred = Strong(100))
        using (SKFont fifty = Words(50))
        {
            wide = Letters.Width(hundred, t.Value) + (t.Unit.Length > 0 ? 12 + Letters.Width(fifty, t.Unit) : 0);
        }

        if (wide > 0)
        {
            size = Math.Min(size, width / wide * 100);
        }

        size = MathF.Floor(Math.Max(size, 8));
        using SKFont big = Strong(size);
        using SKFont small = Words(MathF.Round(size * 0.5f));
        float baseline = top + Letters.Cap(big);
        string value = Letters.Cut(big, t.Value, width);
        bool unit = t.Unit.Length > 0 && value == t.Value;
        float x = left;
        if (Centred)
        {
            float all = Letters.Width(big, value) + (unit ? size * 0.12f + Letters.Width(small, t.Unit) : 0);
            x = left + (width - all) / 2;
        }

        Letters.Draw(_c, value, x, baseline, big, ValueInk(t));
        if (unit)
        {
            Letters.Draw(_c, t.Unit, x + Letters.Width(big, value) + size * 0.12f, baseline, small, _ink.Muted);
        }

        return baseline;
    }

    // -- the kinds ---------------------------------------------------------------------------

    /// <summary>A value: the number or the words big, the day under it, the day's range in words at the foot.</summary>
    private void Value(PictureTile t, SKRect inner, float size)
    {
        float top = LabelLine(t, inner, size, "");
        if (t.Look == TileLook.Missing)
        {
            Why(t.Foot, inner, size, top);
            return;
        }

        float room = inner.Bottom - top;
        bool foot = t.Foot.Length > 0 && room >= size * 4.4f;
        float footHeight = foot ? size * 1.35f : 0;
        bool day = t.Series.Count > 0 && room - footHeight >= size * 2.8f;
        float valueHeight = (room - footHeight) * (day ? 0.5f : 0.9f);
        float baseline = BigValue(t, inner.Left, top + size * 0.2f, inner.Width, valueHeight);
        if (day)
        {
            SKRect box = new SKRect(inner.Left, baseline + size * 0.45f, inner.Right, inner.Bottom - footHeight - (foot ? size * 0.25f : 0));
            if (box.Height >= 6)
            {
                Spark(t, box);
            }
        }

        if (foot)
        {
            FootLine(t.Foot, inner, size);
        }
    }

    /// <summary>A switch: its state as a switch drawn on (or off) and its word, the day under it, the share of it on at the foot.</summary>
    private void Switch(PictureTile t, SKRect inner, float size)
    {
        float top = LabelLine(t, inner, size, "");
        if (t.Look == TileLook.Missing)
        {
            Why(t.Foot, inner, size, top);
            return;
        }

        float room = inner.Bottom - top;
        bool foot = t.Foot.Length > 0 && room >= size * 4.2f;
        float footHeight = foot ? size * 1.5f : 0;
        bool day = t.Series.Count > 0 && room - footHeight >= size * 3.6f;
        float row = Math.Min((room - footHeight) * (day ? 0.5f : 0.85f), size * 2.6f);
        float pill = Math.Max(8, MathF.Round(row * 0.8f));
        float y = MathF.Round(top + size * 0.25f);
        using SKFont word = Strong(MathF.Round(pill * 0.95f));
        float trackWidth = MathF.Round(pill * 1.75f);
        float left = inner.Left;
        if (Centred)
        {
            left = MathF.Round(inner.MidX - (trackWidth + pill * 0.45f + Letters.Width(word, t.Value)) / 2);
        }

        SKRect track = new SKRect(left, y, left + trackWidth, y + pill);
        bool on = t.On == true;
        bool stale = t.Look == TileLook.Stale;
        using (SKPaint paint = new SKPaint { IsAntialias = !Mono })
        {
            if (Mono)
            {
                paint.Color = _ink.Text;
                paint.Style = on ? SKPaintStyle.Fill : SKPaintStyle.Stroke;
                paint.StrokeWidth = 1;
                _c.DrawRoundRect(track, pill / 2, pill / 2, paint);
                paint.Style = SKPaintStyle.Fill;
                paint.Color = on ? _ink.Back : _ink.Text;
            }
            else
            {
                paint.Color = on ? (stale ? _ink.Muted : _ink.Series) : _ink.Grid;
                _c.DrawRoundRect(track, pill / 2, pill / 2, paint);
                paint.Color = on ? _ink.Text : _ink.Muted;
            }

            float knob = pill * 0.36f;
            float cx = on ? track.Right - pill / 2 : track.Left + pill / 2;
            _c.DrawCircle(cx, track.MidY, knob, paint);
        }

        float wordX = track.Right + pill * 0.45f;
        Letters.Draw(_c, Letters.Cut(word, t.Value, inner.Right - wordX), wordX, track.MidY + Letters.Cap(word) / 2, word, ValueInk(t));

        if (day)
        {
            SKRect box = new SKRect(inner.Left, track.Bottom + size * 0.6f, inner.Right, inner.Bottom - footHeight - (foot ? size * 0.25f : 0));
            if (box.Height >= 4)
            {
                Spark(t, box);
            }
        }

        if (foot)
        {
            FootLine(t.Foot, inner, size);
        }
    }

    /// <summary>A gauge: a half circle from its lowest end to its highest, filled up to the value; the value in it, the ends under it.</summary>
    private void Gauge(PictureTile t, SKRect inner, float size)
    {
        float top = LabelLine(t, inner, size, "");
        if (t.Look == TileLook.Missing)
        {
            Why(t.Foot, inner, size, top);
            return;
        }

        float endSize = Math.Max(8, MathF.Round(size * 0.9f));
        float room = inner.Bottom - top - endSize * 1.5f;
        float radius = Math.Min(inner.Width / 2.16f, room / 1.08f);
        if (radius < 10 || t.Number is null)
        {
            BigValue(t, inner.Left, top + size * 0.2f, inner.Width, (inner.Bottom - top) * 0.8f);
            return;
        }

        float stroke = Mono ? Math.Max(2, MathF.Round(radius * 0.16f)) : radius * 0.16f;
        float block = radius * 1.08f + endSize * 1.5f;
        float cx = inner.MidX;
        float cy = top + (inner.Bottom - top - block) / 2 + radius * 1.08f;
        SKRect arc = new SKRect(cx - radius, cy - radius, cx + radius, cy + radius);
        double span = t.Max - t.Min;
        float share = span > 0 ? (float)Math.Clamp((t.Number.Value - t.Min) / span, 0, 1) : 0;
        using (SKPaint paint = new SKPaint { IsAntialias = !Mono, Style = SKPaintStyle.Stroke, StrokeWidth = stroke })
        {
            if (Mono)
            {
                paint.StrokeWidth = 1;
                paint.Color = _ink.Text;
                _c.DrawArc(arc, 180, 180, false, paint);
                paint.StrokeWidth = stroke;
            }
            else
            {
                paint.Color = _ink.Grid;
                _c.DrawArc(arc, 180, 180, false, paint);
            }

            if (share > 0)
            {
                paint.Color = t.Look == TileLook.Stale ? _ink.Muted : _ink.Series;
                _c.DrawArc(arc, 180, 180 * share, false, paint);
            }
        }

        // The value inside the arc, centred over its middle.
        float valueSize = MathF.Floor(radius * 0.46f / 0.74f);
        using (SKFont big = Strong(valueSize))
        using (SKFont small = Words(MathF.Round(valueSize * 0.5f)))
        {
            float wide = Letters.Width(big, t.Value) + (t.Unit.Length > 0 ? valueSize * 0.12f + Letters.Width(small, t.Unit) : 0);
            float most = radius * 1.4f;
            if (wide > most)
            {
                valueSize = MathF.Floor(valueSize * most / wide);
                big.Size = valueSize;
                small.Size = MathF.Round(valueSize * 0.5f);
                wide = Letters.Width(big, t.Value) + (t.Unit.Length > 0 ? valueSize * 0.12f + Letters.Width(small, t.Unit) : 0);
            }

            float x = cx - wide / 2;
            float baseline = cy - radius * 0.075f;
            Letters.Draw(_c, t.Value, x, baseline, big, ValueInk(t));
            if (t.Unit.Length > 0)
            {
                Letters.Draw(_c, t.Unit, x + Letters.Width(big, t.Value) + valueSize * 0.12f, baseline, small, _ink.Muted);
            }
        }

        using (SKFont end = Words(endSize))
        {
            float baseline = cy + endSize * 1.3f;
            Letters.Draw(_c, ValueWords.Number(t.Min, t.UnitCode), cx - radius, baseline, end, _ink.Muted, SKTextAlign.Center);
            Letters.Draw(_c, ValueWords.Number(t.Max, t.UnitCode), cx + radius, baseline, end, _ink.Muted, SKTextAlign.Center);
        }
    }

    /// <summary>A graph: the value over its span with its axes - numbers on the left, times along the bottom when there is room.</summary>
    private void Graph(PictureTile t, SKRect inner, float size)
    {
        float top = LabelLine(t, inner, size, t.Span);
        if (t.Look == TileLook.Missing)
        {
            Why(t.Foot, inner, size, top);
            return;
        }

        SKRect area = new SKRect(inner.Left, top + size * 0.2f, inner.Right, inner.Bottom);
        float tickSize = Math.Max(8, MathF.Round(size * 0.85f));
        using SKFont tick = Words(tickSize);
        if (t.Series.Count == 0)
        {
            Letters.Draw(_c, Letters.Cut(tick, "No readings in this span.", area.Width), area.MidX, area.MidY + Letters.Cap(tick) / 2, tick,
                         _ink.Muted, SKTextAlign.Center);
            return;
        }

        int aboutY = Math.Clamp((int)(area.Height / (tickSize * 2.8f)), 2, 5);
        List<double> marks;
        List<string> words = new List<string>();
        if (t.Bool)
        {
            marks = aboutY >= 3 ? new List<double> { 0, 0.5, 1 } : new List<double> { 0, 1 };
            foreach (double m in marks)
            {
                words.Add($"{Math.Round(m * 100).ToString(CultureInfo.InvariantCulture)} %");
            }
        }
        else
        {
            marks = Ticks.Numbers(t.Series.Min(p => p.Min), t.Series.Max(p => p.Max), aboutY).ToList();
            int decimals = marks.Count > 1 ? Ticks.DecimalsOf(marks[1] - marks[0]) : 0;
            foreach (double m in marks)
            {
                words.Add(t.Unit.Length > 0 ? $"{ValueWords.Fixed(m, decimals)} {t.Unit}" : ValueWords.Fixed(m, decimals));
            }
        }

        double lo = marks[0];
        double hi = marks[^1] > lo ? marks[^1] : lo + 1;
        bool times = area.Height >= tickSize * 5.5f;
        float cap = Letters.Cap(tick);
        float numbersWidth = words.Max(w => Letters.Width(tick, w));
        SKRect plot = new SKRect(area.Left + numbersWidth + tickSize * 0.5f, area.Top + cap / 2 + 1, area.Right - 1,
                                 area.Bottom - (times ? tickSize * 1.7f : cap / 2 + 1));
        if (plot.Width < 12 || plot.Height < 8)
        {
            Spark(t, area);
            return;
        }

        float Y(double v) => plot.Bottom - (float)((v - lo) / (hi - lo)) * plot.Height;
        using (SKPaint grid = new SKPaint { Color = _ink.Grid, StrokeWidth = 1, IsAntialias = false })
        {
            for (int i = 0; i < marks.Count; i++)
            {
                float y = MathF.Round(Y(marks[i])) + 0.5f;
                if (!Mono || i == 0)
                {
                    _c.DrawLine(plot.Left, y, plot.Right, y, grid);
                }

                Letters.Draw(_c, words[i], plot.Left - tickSize * 0.4f, y + cap / 2, tick, _ink.Muted, SKTextAlign.Right);
            }
        }

        if (times)
        {
            double span = (t.To - t.From).TotalSeconds;
            int aboutX = Math.Clamp((int)(plot.Width / (tickSize * 6)), 2, 6);
            foreach ((DateTimeOffset at, string w) in Ticks.Times(t.From, t.To, aboutX, _picture.Zone))
            {
                double share = (at - t.From).TotalSeconds / span;
                if (share < 0.04 || share > 0.96)
                {
                    continue;
                }

                Letters.Draw(_c, w, plot.Left + (float)share * plot.Width, plot.Bottom + tickSize * 1.35f, tick, _ink.Muted, SKTextAlign.Center);
            }
        }

        Plot(t, plot, lo, hi, false);
    }

    /// <summary>Text of its own: the title as large as fits, and a quiet note under it.</summary>
    private void Text(PictureTile t, SKRect inner, float size)
    {
        bool foot = t.Foot.Length > 0;
        float footRoom = foot ? size * 1.7f : 0;
        float big = Math.Min((inner.Height - footRoom) * 0.42f / 0.74f, 48);
        big = MathF.Floor(Math.Max(8, Math.Min(big, Letters.FitWidth(ScreenFonts.Bold, t.Label, inner.Width, big))));
        using SKFont f = Strong(big);
        float block = Letters.Cap(f) + footRoom;
        float baseline = inner.Top + (inner.Height - block) / 2 + Letters.Cap(f);
        float x = _alone ? inner.MidX : inner.Left;
        SKTextAlign align = _alone ? SKTextAlign.Center : SKTextAlign.Left;
        Letters.Draw(_c, Letters.Cut(f, t.Label, inner.Width), x, baseline, f, _ink.Text, align);
        if (foot)
        {
            using SKFont note = Words(size);
            Letters.Draw(_c, Letters.Cut(note, t.Foot, inner.Width), x, baseline + size * 1.7f, note, _ink.Muted, align);
        }
    }

    /// <summary>The clock: the time big, the date under it, at the display's own time; centred when it is the whole screen.</summary>
    private void Clock(PictureTile t, SKRect inner, float size)
    {
        DateTime local = _picture.Local;
        string time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        float top = LabelLine(t, inner, size, "");
        float room = inner.Bottom - top;
        float big = Math.Min(room * 0.6f / 0.74f, Letters.FitWidth(ScreenFonts.Bold, time, inner.Width * (_alone ? 0.86f : 1f), 400));
        big = MathF.Floor(Math.Max(8, big));
        using SKFont f = Strong(big);
        float dateSize = Math.Clamp(Math.Max(MathF.Round(big * 0.2f), _alone ? 8 : size), 8, 40);
        string date = local.ToString("dddd d MMMM", CultureInfo.InvariantCulture);
        using SKFont d = Words(dateSize);
        if (Letters.Width(d, date) > inner.Width)
        {
            date = local.ToString("ddd d MMM", CultureInfo.InvariantCulture);
        }

        bool dated = Letters.Width(d, date) <= inner.Width && room >= Letters.Cap(f) + dateSize * 2;
        float gap = big * 0.3f;
        float block = Letters.Cap(f) + (dated ? gap + Letters.Cap(d) : 0);
        float baseline = top + (room - block) / 2 + Letters.Cap(f);
        float x = _alone ? inner.MidX : inner.Left;
        SKTextAlign align = _alone ? SKTextAlign.Center : SKTextAlign.Left;
        Letters.Draw(_c, time, x, baseline, f, _ink.Text, align);
        if (dated)
        {
            Letters.Draw(_c, date, x, baseline + gap + Letters.Cap(d), d, _ink.Muted, align);
        }
    }

    // -- the history -------------------------------------------------------------------------

    /// <summary>The history small, between its own lowest and highest, the last point marked.</summary>
    private void Spark(PictureTile t, SKRect box)
    {
        if (t.Series.Count == 0)
        {
            return;
        }

        if (t.Bool)
        {
            Plot(t, box, 0, 1, true);
            return;
        }

        double lo = t.Series.Min(p => p.Min);
        double hi = t.Series.Max(p => p.Max);
        if (hi - lo < 1e-9)
        {
            lo -= 0.5;
            hi += 0.5;
        }

        Plot(t, box, lo, hi, true);
    }

    /// <summary>
    /// The steps in the box between lo and hi: a number as the line of their
    /// averages over the band of their lowest to highest, a gap where there
    /// were no readings; a bool as columns of the share of each step it was on.
    /// </summary>
    private void Plot(PictureTile t, SKRect box, double lo, double hi, bool markLast)
    {
        IReadOnlyList<SeriesPoint> points = t.Series;
        double span = (t.To - t.From).TotalSeconds;
        if (span <= 0 || points.Count == 0)
        {
            return;
        }

        double step = Step(points, span);
        float X(DateTimeOffset at) => box.Left + (float)Math.Clamp((at - t.From).TotalSeconds / span, 0, 1) * box.Width;
        float Y(double v) => box.Bottom - (float)Math.Clamp((v - lo) / (hi - lo), 0, 1) * box.Height;
        if (t.Bool)
        {
            Columns(points, box, step, X, Y);
            return;
        }

        float stroke = Mono ? 1 : Math.Clamp(box.Height / 22f, 1.25f, 2.5f);
        SKColor line = t.Look == TileLook.Stale ? _ink.Muted : _ink.Series;
        using SKPaint band = new SKPaint { Color = _ink.Band, IsAntialias = true, Style = SKPaintStyle.Fill };
        using SKPaint pen = new SKPaint
        {
            Color = line,
            IsAntialias = !Mono,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = stroke,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
        };
        foreach (List<SeriesPoint> run in Runs(points, step))
        {
            if (run.Count == 1)
            {
                // A lone step: a short stroke the width of its step.
                float half = Math.Max(stroke, (float)(step / span) * box.Width / 2);
                float x = X(run[0].At);
                float y = Y(run[0].Avg);
                _c.DrawLine(x - half, y, x + half, y, pen);
                continue;
            }

            if (!Mono)
            {
                using SKPathBuilder outline = new SKPathBuilder();
                outline.MoveTo(X(run[0].At), Y(run[0].Max));
                for (int i = 1; i < run.Count; i++)
                {
                    outline.LineTo(X(run[i].At), Y(run[i].Max));
                }

                for (int i = run.Count - 1; i >= 0; i--)
                {
                    outline.LineTo(X(run[i].At), Y(run[i].Min));
                }

                outline.Close();
                using SKPath area = outline.Detach();
                _c.DrawPath(area, band);
            }

            using SKPathBuilder trace = new SKPathBuilder();
            trace.MoveTo(X(run[0].At), Y(run[0].Avg));
            for (int i = 1; i < run.Count; i++)
            {
                trace.LineTo(X(run[i].At), Y(run[i].Avg));
            }

            using SKPath path = trace.Detach();
            _c.DrawPath(path, pen);
        }

        if (markLast)
        {
            SeriesPoint last = points[^1];
            using SKPaint dot = new SKPaint { Color = line, IsAntialias = !Mono, Style = SKPaintStyle.Fill };
            float r = Mono ? 1.5f : stroke * 1.7f;
            _c.DrawCircle(X(last.At), Y(last.Avg), r, dot);
        }
    }

    private void Columns(IReadOnlyList<SeriesPoint> points, SKRect box, double step, Func<DateTimeOffset, float> x, Func<double, float> y)
    {
        using SKPaint baseLine = new SKPaint { Color = _ink.Grid, StrokeWidth = 1, IsAntialias = false };
        _c.DrawLine(box.Left, MathF.Round(box.Bottom) - 0.5f, box.Right, MathF.Round(box.Bottom) - 0.5f, baseLine);
        using SKPaint fill = new SKPaint { Color = _ink.Series, IsAntialias = false, Style = SKPaintStyle.Fill };
        TimeSpan half = TimeSpan.FromSeconds(step / 2);
        foreach (SeriesPoint p in points)
        {
            if (p.Avg <= 0)
            {
                continue;
            }

            float left = MathF.Round(x(p.At - half));
            float right = MathF.Round(x(p.At + half));
            if (right - left >= 3)
            {
                right -= 1;
            }

            right = Math.Max(right, left + 1);
            _c.DrawRect(new SKRect(left, MathF.Round(y(p.Avg)), right, MathF.Round(box.Bottom)), fill);
        }
    }

    /// <summary>The length of one step: the shortest time between two points (a series has a point a step at most).</summary>
    private static double Step(IReadOnlyList<SeriesPoint> points, double span)
    {
        double step = double.MaxValue;
        for (int i = 1; i < points.Count; i++)
        {
            double d = (points[i].At - points[i - 1].At).TotalSeconds;
            if (d > 0 && d < step)
            {
                step = d;
            }
        }

        return step == double.MaxValue ? span / ScreenDrawer.DayPoints : step;
    }

    /// <summary>The points in runs with no gap longer than 1.6 steps.</summary>
    private static List<List<SeriesPoint>> Runs(IReadOnlyList<SeriesPoint> points, double step)
    {
        List<List<SeriesPoint>> runs = new List<List<SeriesPoint>>();
        List<SeriesPoint> run = new List<SeriesPoint>();
        for (int i = 0; i < points.Count; i++)
        {
            if (i > 0 && (points[i].At - points[i - 1].At).TotalSeconds > step * 1.6)
            {
                runs.Add(run);
                run = new List<SeriesPoint>();
            }

            run.Add(points[i]);
        }

        runs.Add(run);
        return runs;
    }
}
