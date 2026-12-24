using System.Globalization;
using Microsoft.Extensions.Options;
using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>
/// Draws what a display shows (docs/ARCHITECTURE.md 8): its screen's
/// dashboard with the values of the owner's controllers as they are now and
/// their history - or the clock, when it has none - at the display's size,
/// in its time zone. The frame goes into ScreenFrames, where the controller's
/// session finds it; the panel's preview is that same frame. With it goes the
/// screen as the controller would draw it itself (BuiltScreens): its layout's
/// key and its settings, sent in place of the frame to a controller whose
/// firmware was built with that layout - and for such a controller what only
/// the server knows: the other controllers' values on the screen, and its
/// histories in whole steps of the clock.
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
    private readonly ScreensOptions _options;

    public ScreenDrawer(Accounts accounts, Catalog catalog, IScreens screens, IDashboards dashboards, IReadings readings, IScreenPainter painter,
                        ScreenFrames frames, IOptions<ThingsOptions> things, IOptions<ScreensOptions> options)
    {
        _accounts = accounts;
        _catalog = catalog;
        _screens = screens;
        _dashboards = dashboards;
        _readings = readings;
        _painter = painter;
        _frames = frames;
        _things = things.Value;
        _options = options.Value;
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
        List<TileSetting> settings = new List<TileSetting>();
        List<OtherValue> others = new List<OtherValue>();
        List<HistoryWanted> wanted = new List<HistoryWanted>();
        (int columns, int rows, IReadOnlyList<PictureTile> tiles) = await Lay(board, thing, now, true, shows, settings, others, wanted);

        ScreenPicture picture = new ScreenPicture(display.Width, display.Height, display.Round, display.Mono, columns, rows, tiles, now,
                                                  ScreenZones.Of(zone))
        {
            Name = board?.Name ?? "",
            Online = thing.IsOnline(now, _things.Online),
        };
        ScreenFrame frame = _painter.Paint(picture);
        bool clocked = tiles.Any(t => t.Kind == TileKind.Clock || t.Note.Length > 0);
        ScreenBuild? build = Build(display.Device.Id, columns, rows, tiles, settings, ScreenZones.Of(zone), now, board?.Name ?? "");
        if (build is not null && _frames.Drawing(thing.Id, display.Device.Id) is { Built: true })
        {
            build = await WithNews(build, _frames.Drawn(thing.Id, display.Device.Id)?.Build, others, wanted, now);
        }

        DrawnScreen drawn = new DrawnScreen(thing.Id, display.Device.Id, thing.OwnerId, frame, now, board?.Id, zone, shows, clocked)
        {
            Build = build,
        };
        _frames.Put(drawn);
        return drawn;
    }

    /// <summary>
    /// The screen with a dashboard that is not kept - a draft of the panel's screen editor (docs/ARCHITECTURE.md 11.4) - as its controller
    /// would draw it itself, with the other controllers' values and the histories it would be sent, at the display's time zone: null when a
    /// controller cannot lay it out. Nothing is drawn, kept or sent.
    /// </summary>
    public async Task<ScreenBuild?> Draft(Thing thing, Display display, Dashboard board, string zone)
    {
        DateTimeOffset now = _accounts.Now;
        List<TileSetting> settings = new List<TileSetting>();
        List<OtherValue> others = new List<OtherValue>();
        List<HistoryWanted> wanted = new List<HistoryWanted>();
        (int columns, int rows, IReadOnlyList<PictureTile> tiles) = await Lay(board, thing, now, false, new HashSet<string>(), settings, others, wanted);
        ScreenBuild? build = Build(display.Device.Id, columns, rows, tiles, settings, ScreenZones.Of(zone), now, board.Name);
        return build is null ? null : await WithNews(build, null, others, wanted, now);
    }

    /// <summary>
    /// The grid and the tiles of a screen: the clock with no dashboard, the dashboard's name on an empty one, else its tiles with their values
    /// and history - and each tile's settings, the other controllers' values on it and the histories it shows, for a controller's own screen.
    /// painted: the server paints the tiles, so each value's history is read for them; a draft's are only laid out, and the histories its
    /// controller would be sent are read once, in WithNews.
    /// </summary>
    private async Task<(int Columns, int Rows, IReadOnlyList<PictureTile> Tiles)> Lay(Dashboard? board, Thing thing, DateTimeOffset now, bool painted,
                                                                                         HashSet<string> shows, List<TileSetting> settings,
                                                                                         List<OtherValue> others, List<HistoryWanted> wanted)
    {
        if (board is null)
        {
            settings.Add(new TileSetting("", TileSource.None, "", "", 0, 0, 0));
            return (1, 1, new[] { new PictureTile(TileKind.Clock, 0, 0, 1, 1, "") });
        }

        if (board.Tiles.Count == 0)
        {
            settings.Add(new TileSetting(board.Name, TileSource.None, "", "", 0, 0, 0));
            return (1, 1, new[] { new PictureTile(TileKind.Text, 0, 0, 1, 1, board.Name) { Foot = "No tiles yet." } });
        }

        return (board.Columns, board.Rows, await Tiles(board, thing, now, painted, shows, settings, others, wanted));
    }

    /// <summary>The screen as its controller would draw it itself: null when a controller cannot lay it out.</summary>
    public static ScreenBuild? Build(string device, int columns, int rows, IReadOnlyList<PictureTile> tiles, IReadOnlyList<TileSetting> settings,
                                     TimeZoneInfo zone, DateTimeOffset now, string name)
    {
        if (!BuiltScreens.Fits(columns, rows, tiles) || settings.Count != tiles.Count)
        {
            return null;
        }

        byte[] layout = BuiltScreens.Layout(device, columns, rows, tiles);
        uint key = BuiltScreens.Key(layout);
        byte[] bytes = BuiltScreens.Settings(key, ZoneClock.Of(zone, now), name, settings);
        return new ScreenBuild(layout, key, bytes, Crc32.Of(bytes));
    }

    /// <summary>
    /// The build with what only the server knows for it (docs/PROTOCOL.md 8.2, 8.3): the other controllers' values as they stand, and the
    /// histories - the build before's while they are the same ones and younger than Screens:GraphEveryMinutes, so that they change once in
    /// that time at most.
    /// </summary>
    private async Task<ScreenBuild> WithNews(ScreenBuild build, ScreenBuild? before, IReadOnlyList<OtherValue> others,
                                             IReadOnlyList<HistoryWanted> wanted, DateTimeOffset now)
    {
        byte[] values = others.Count == 0 ? Array.Empty<byte>() : BuiltScreens.Values(build.SettingsCrc, others);
        byte[] histories = Array.Empty<byte>();
        DateTimeOffset at = now;
        if (before?.Histories is { } kept && before.SettingsCrc == build.SettingsCrc && before.HistoriesFor.SequenceEqual(wanted)
            && now - before.HistoriesAt < _options.GraphEvery)
        {
            histories = kept;
            at = before.HistoriesAt;
        }
        else if (wanted.Count > 0)
        {
            histories = BuiltScreens.Histories(build.SettingsCrc, await Histories(wanted, now));
        }

        return build with
        {
            Values = values,
            ValuesCrc = Crc32.Of(values),
            Histories = histories,
            HistoriesCrc = Crc32.Of(histories),
            HistoriesFor = wanted,
            HistoriesAt = at,
        };
    }

    /// <summary>
    /// The histories on a screen in whole steps of the clock, closed steps only, counted once for every value of a controller over the same
    /// span and steps. A screen whose histories would be more bytes than a controller takes gets fewer, longer steps.
    /// </summary>
    private async Task<IReadOnlyList<TileHistory>> Histories(IReadOnlyList<HistoryWanted> wanted, DateTimeOffset now)
    {
        // the bytes: 6 of the head, 16 of each history and 13 of each of its steps (docs/PROTOCOL.md 8.3)
        int fit = ((BuiltScreens.MaxHistories - 6) / Math.Max(1, wanted.Count) - 16) / 13;
        Dictionary<(Guid, int, int), (DateTimeOffset End, ILookup<string, ReadingStep> Steps)> counted =
            new Dictionary<(Guid, int, int), (DateTimeOffset End, ILookup<string, ReadingStep> Steps)>();
        List<TileHistory> histories = new List<TileHistory>();
        foreach (HistoryWanted w in wanted)
        {
            int steps = Math.Clamp(Math.Min(w.Steps, fit), 1, BuiltScreens.MaxSteps);
            (Guid, int, int) key = (w.ThingId, w.Hours, steps);
            if (!counted.TryGetValue(key, out (DateTimeOffset End, ILookup<string, ReadingStep> Steps) c))
            {
                long stepMs = (long)w.Hours * 3_600_000 / steps;
                long endMs = now.ToUnixTimeMilliseconds() / stepMs * stepMs;
                DateTimeOffset from = DateTimeOffset.FromUnixTimeMilliseconds(endMs - stepMs * steps);
                // a step more than the history's: the one still open, which does not go
                IReadOnlyList<ReadingStep> all = await _readings.Steps(w.ThingId, null, null, from, stepMs / 1000.0, steps + 1);
                c = (DateTimeOffset.FromUnixTimeMilliseconds(endMs), all.Where(s => s.Step < steps).ToLookup(s => s.Driver + "." + s.Name));
                counted[key] = c;
            }

            histories.Add(new TileHistory(w.Tile, w.Bool, w.Hours * 3600, steps, c.End, c.Steps[w.Driver + "." + w.Name].ToList()));
        }

        return histories;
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

    /// <summary>
    /// The dashboard's tiles with their values and history, and for a controller's own screen each one's settings, the other controllers'
    /// values on it and the histories it shows.
    /// </summary>
    private async Task<IReadOnlyList<PictureTile>> Tiles(Dashboard board, Thing display, DateTimeOffset now, bool painted, HashSet<string> shows,
                                                         List<TileSetting> settings, List<OtherValue> others, List<HistoryWanted> wanted)
    {
        Guid ownerId = display.OwnerId;
        Dictionary<Guid, Thing> things = (await _accounts.Things.ListOf(ownerId)).ToDictionary(t => t.Id);
        ILookup<Guid, ThingProperty> properties = (await _accounts.Things.PropertiesOf(ownerId)).ToLookup(p => p.ThingId);
        Dictionary<(Guid, int, int), ILookup<string, SeriesPoint>> histories = new Dictionary<(Guid, int, int), ILookup<string, SeriesPoint>>();
        List<PictureTile> tiles = new List<PictureTile>();
        foreach (DashboardTile tile in board.Tiles)
        {
            if (!TileKind.ShowsValue(tile.Kind))
            {
                tiles.Add(new PictureTile(tile.Kind, tile.X, tile.Y, tile.W, tile.H, tile.Title));
                settings.Add(new TileSetting(tile.Title, TileSource.None, "", "", 0, 0, 0));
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
            TileSetting setting = Setting(tile, basic.Label, display.Id);
            int place = tiles.Count;
            settings.Add(setting);
            if (t is null || p is null)
            {
                string why = t is null ? "Its controller is no longer here." : "Its controller has no such value now.";
                tiles.Add(basic with { Look = TileLook.Missing, Foot = why });
                if (setting.Source == TileSource.Other)
                {
                    others.Add(new OtherValue(place, t is null ? OtherState.NoController : OtherState.NoValue, PropertyType.Text, "", "", "", now));
                }

                continue;
            }

            if (setting.Source == TileSource.Other)
            {
                others.Add(new OtherValue(place, StateOf(t, p, now), p.Type, p.Name, p.Unit, p.Value, p.ReportedAt));
            }

            int hours = tile.Kind == TileKind.Graph ? Math.Max(1, tile.Hours) : 24;
            int points = tile.Kind == TileKind.Graph ? GraphPoints : DayPoints;
            DateTimeOffset from = now.AddHours(-hours);
            IReadOnlyList<SeriesPoint> history = Array.Empty<SeriesPoint>();
            if (p.Type != PropertyType.Text && tile.Kind != TileKind.Gauge)
            {
                if (painted)
                {
                    history = await History(histories, t.Id, p, from, now, hours, points);
                }

                wanted.Add(new HistoryWanted(place, t.Id, p.Driver, p.Name, p.Type == PropertyType.Bool, hours, points));
            }

            tiles.Add(Tile(basic, tile, t, p, history, from, now, hours));
        }

        return tiles;
    }

    /// <summary>A value tile's settings: its label, its own value's device and name or another's, a gauge's ends, a graph's span.</summary>
    private static TileSetting Setting(DashboardTile tile, string label, Guid display)
    {
        bool own = tile.ThingId == display;
        float min = tile.Kind == TileKind.Gauge ? (float)(tile.Min ?? 0) : 0;
        float max = tile.Kind == TileKind.Gauge ? (float)(tile.Max ?? 100) : 0;
        ushort hours = tile.Kind == TileKind.Graph ? (ushort)Math.Clamp(tile.Hours, 1, ushort.MaxValue) : (ushort)0;
        return new TileSetting(label, own ? TileSource.Own : TileSource.Other, own ? tile.Driver : "", own ? tile.Name : "", min, max, hours);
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

    /// <summary>How another controller's value stands, for a screen a controller draws itself (OtherState).</summary>
    private byte StateOf(Thing t, ThingProperty p, DateTimeOffset now)
    {
        if (!t.IsOnline(now, _things.Online))
        {
            return OtherState.Offline;
        }

        return p.Desired is not null && !PropertyValue.Same(p.Type, p.Desired, p.Value) ? OtherState.Waiting : OtherState.Live;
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
