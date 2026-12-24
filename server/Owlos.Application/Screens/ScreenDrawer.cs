using System.Globalization;
using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// Draws what a display shows (docs/ARCHITECTURE.md 8): its screen's
/// dashboard with the values of the owner's controllers as they are now and
/// their history - or the clock, when it has none - at the display's size,
/// in its time zone. The frame goes into ScreenFrames, where the controller's
/// session finds it; the panel's preview is that same frame.
/// </summary>
public sealed class ScreenDrawer
{
    /// <summary>Points of the day under a value or a switch (as on the dashboard in the browser), and of a graph.</summary>
    public const int DayPoints = 96;
    public const int GraphPoints = 120;

    public const string Waiting = "Waiting for the controller.";

    private readonly Accounts _accounts;
    private readonly Catalog _catalog;
    private readonly IScreens _screens;
    private readonly IDashboards _dashboards;
    private readonly IReadings _readings;
    private readonly IScreenPainter _painter;
    private readonly ScreenFrames _frames;
    private readonly ThingsOptions _things;

    public ScreenDrawer(Accounts accounts, Catalog catalog, IScreens screens, IDashboards dashboards, IReadings readings, IScreenPainter painter,
                        ScreenFrames frames, IOptions<ThingsOptions> things)
    {
        _accounts = accounts;
        _catalog = catalog;
        _screens = screens;
        _dashboards = dashboards;
        _readings = readings;
        _painter = painter;
        _frames = frames;
        _things = things.Value;
    }

    public async Task<DrawnScreen> Draw(Thing thing, Display display)
    {
        DateTimeOffset now = _accounts.Now;
        Screen? screen = await _screens.Get(thing.Id, display.Device.Id);
        string zone = screen?.TimeZone ?? Screen.DefaultTimeZone;
        Dashboard? board = null;
        if (screen?.DashboardId is { } id)
        {
            Dashboard? found = await _dashboards.ById(id);
            if (found is not null && found.OwnerId == thing.OwnerId)
            {
                board = found;
            }
        }

        HashSet<string> shows = new HashSet<string>();
        int columns = 1;
        int rows = 1;
        IReadOnlyList<PictureTile> tiles;
        if (board is null)
        {
            tiles = new[] { new PictureTile(TileKind.Clock, 0, 0, 1, 1, "") };
        }
        else if (board.Tiles.Count == 0)
        {
            tiles = new[] { new PictureTile(TileKind.Text, 0, 0, 1, 1, board.Name) { Foot = "No tiles yet." } };
        }
        else
        {
            columns = board.Columns;
            rows = board.Rows;
            tiles = await Tiles(board, thing.OwnerId, now, shows);
        }

        ScreenPicture picture = new ScreenPicture(display.Width, display.Height, display.Round, display.Mono, columns, rows, tiles, now,
                                                  ScreenZones.Of(zone));
        ScreenFrame frame = _painter.Paint(picture);
        bool clocked = tiles.Any(t => t.Kind == TileKind.Clock || t.Note.Length > 0);
        DrawnScreen drawn = new DrawnScreen(thing.Id, display.Device.Id, thing.OwnerId, frame, now, board?.Id, zone, shows, clocked);
        _frames.Put(drawn);
        return drawn;
    }

    /// <summary>A graph's span in words, as the dashboard says it: "6 h", "1 day", "1 week".</summary>
    public static string SpanWords(int hours)
    {
        if (hours < 24)
        {
            return $"{hours} h";
        }

        switch (hours)
        {
            case 24:
                return "1 day";
            case 168:
                return "1 week";
            case 720:
                return "1 month";
        }

        return hours % 24 == 0 ? $"{hours / 24} days" : $"{hours} h";
    }

    private async Task<IReadOnlyList<PictureTile>> Tiles(Dashboard board, Guid ownerId, DateTimeOffset now, HashSet<string> shows)
    {
        Dictionary<Guid, Thing> things = (await _accounts.Things.ListOf(ownerId)).ToDictionary(t => t.Id);
        ILookup<Guid, ThingProperty> properties = (await _accounts.Things.PropertiesOf(ownerId)).ToLookup(p => p.ThingId);
        Dictionary<(Guid, int, int), ILookup<string, SeriesPoint>> histories = new Dictionary<(Guid, int, int), ILookup<string, SeriesPoint>>();
        List<PictureTile> tiles = new List<PictureTile>();
        foreach (DashboardTile tile in board.Tiles)
        {
            if (!TileKind.ShowsValue(tile.Kind))
            {
                tiles.Add(new PictureTile(tile.Kind, tile.X, tile.Y, tile.W, tile.H, tile.Title));
                continue;
            }

            Thing? t = null;
            if (tile.ThingId is { } thingId && things.TryGetValue(thingId, out Thing? found))
            {
                t = found;
            }

            ThingProperty? p = t is null ? null : properties[t.Id].FirstOrDefault(x => x.Driver == tile.Driver && x.Name == tile.Name);
            if (t is not null)
            {
                shows.Add(ScreenFrames.ThingKey(t.Id));
                shows.Add(ScreenFrames.ValueKey(t.Id, tile.Driver, tile.Name));
            }

            PictureTile basic = new PictureTile(tile.Kind, tile.X, tile.Y, tile.W, tile.H, tile.Title.Length > 0 ? tile.Title : Label(t, tile));
            if (t is null || p is null)
            {
                string why = t is null ? "Its controller is no longer here." : "Its controller has no such value now.";
                tiles.Add(basic with { Look = TileLook.Missing, Foot = why });
                continue;
            }

            int hours = tile.Kind == TileKind.Graph ? Math.Max(1, tile.Hours) : 24;
            int points = tile.Kind == TileKind.Graph ? GraphPoints : DayPoints;
            DateTimeOffset from = now.AddHours(-hours);
            IReadOnlyList<SeriesPoint> history = Array.Empty<SeriesPoint>();
            if (p.Type != PropertyType.Text && tile.Kind != TileKind.Gauge)
            {
                history = await History(histories, t.Id, p, from, now, hours, points);
            }

            tiles.Add(Tile(basic, tile, t, p, history, from, now, hours));
        }

        return tiles;
    }

    /// <summary>The value's steps from then, counted once for every value of its controller over that span.</summary>
    private async Task<IReadOnlyList<SeriesPoint>> History(Dictionary<(Guid, int, int), ILookup<string, SeriesPoint>> histories, Guid thingId, ThingProperty p,
                                                           DateTimeOffset from, DateTimeOffset now, int hours, int points)
    {
        (Guid, int, int) key = (thingId, hours, points);
        if (!histories.TryGetValue(key, out ILookup<string, SeriesPoint>? all))
        {
            double step = (now - from).TotalSeconds / points;
            IReadOnlyList<ReadingStep> steps = await _readings.Steps(thingId, null, null, from, step, points);
            all = steps.OrderBy(s => s.Step)
                .ToLookup(s => s.Driver + "." + s.Name, s => new SeriesPoint(from.AddSeconds((s.Step + 0.5) * step), s.Avg, s.Min, s.Max, s.Count));
            histories[key] = all;
        }

        return all[p.Driver + "." + p.Name].ToList();
    }

    private PictureTile Tile(PictureTile basic, DashboardTile tile, Thing t, ThingProperty p, IReadOnlyList<SeriesPoint> history, DateTimeOffset from,
                             DateTimeOffset now, int hours)
    {
        bool online = t.IsOnline(now, _things.Online);
        bool waiting = p.Desired is not null && !PropertyValue.Same(p.Type, p.Desired, p.Value);
        TileLook look = TileLook.Live;
        if (!online)
        {
            look = TileLook.Stale;
        }
        else if (waiting)
        {
            look = TileLook.Waiting;
        }

        bool isNumber = p.Type is PropertyType.Int or PropertyType.Float;
        PictureTile shown = basic with
        {
            Value = isNumber ? ValueWords.Number(p.Value, p.Unit) : ValueWords.Shown(p.Type, p.Name, p.Unit, p.Value),
            Unit = isNumber ? ValueWords.Unit(p.Unit) : "",
            UnitCode = p.Unit,
            Look = look,
            Note = online ? "" : ValueWords.Ago(p.ReportedAt, now),
            Bool = p.Type == PropertyType.Bool,
            Series = history,
            From = from,
            To = now,
        };
        string foot = waiting ? Waiting : DayFoot(p, history);
        switch (tile.Kind)
        {
            case TileKind.Gauge:
                double? number = null;
                if (double.TryParse(p.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v))
                {
                    number = v;
                }

                return shown with { Number = number, Min = tile.Min ?? 0, Max = tile.Max ?? 100, Foot = waiting ? Waiting : "" };
            case TileKind.Graph:
                return shown with { Span = SpanWords(hours) };
            case TileKind.Switch:
                return shown with { On = p.Type == PropertyType.Bool ? ValueWords.IsTrue(p.Value) : null, Foot = foot };
            default:
                return shown with { Foot = foot };
        }
    }

    /// <summary>The day in words under a value: "Day 20.1 to 22.5 °C", "Motion 6 % of the day"; nothing without a history.</summary>
    private static string DayFoot(ThingProperty p, IReadOnlyList<SeriesPoint> history)
    {
        if (history.Count == 0 || p.Type == PropertyType.Text)
        {
            return "";
        }

        if (p.Type == PropertyType.Bool)
        {
            double share = history.Average(x => x.Avg);
            int percent = (int)Math.Round(share * 100, MidpointRounding.AwayFromZero);
            return $"{ValueWords.BoolWords(p.Name)[0]} {percent.ToString(CultureInfo.InvariantCulture)} % of the day";
        }

        double lo = history.Min(x => x.Min);
        double hi = history.Max(x => x.Max);
        return $"Day {ValueWords.Number(lo, p.Unit)} to {ValueWords.Number(hi, p.Unit)} {ValueWords.Unit(p.Unit)}".TrimEnd();
    }

    /// <summary>A tile's label when the person gave it none, as the dashboard in the browser makes it: "Living room · Air temperature".</summary>
    private string Label(Thing? t, DashboardTile tile)
    {
        if (t is null)
        {
            return $"{tile.Driver}: {tile.Name}";
        }

        WiringDevice? device = t.Wiring.FirstOrDefault(d => d.Id == tile.Driver);
        CatalogDriver? driver = device is null ? null : _catalog.Driver(device.Driver);
        CatalogValue? value = driver?.Values.FirstOrDefault(v => v.Name == tile.Name);
        string deviceWords = device is null ? tile.Driver : (device.Title.Length > 0 ? device.Title : device.Id);
        bool several = driver is null || driver.Values.Count(v => v.Name != "state") > 1;
        if (!several)
        {
            return $"{t.Name} · {deviceWords}";
        }

        string valueWords = value?.Title ?? tile.Name;
        // "Temperature" goes small after the device; "CO2" keeps its capitals.
        if (valueWords.Length > 1 && char.IsUpper(valueWords[0]) && char.IsLower(valueWords[1]))
        {
            valueWords = char.ToLowerInvariant(valueWords[0]) + valueWords[1..];
        }

        return $"{t.Name} · {deviceWords} {valueWords}";
    }
}
