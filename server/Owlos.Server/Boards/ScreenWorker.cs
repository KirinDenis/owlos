using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Server.Boards;

/// <summary>
/// Draws the pictures of the displays of the controllers that are online
/// (docs/ARCHITECTURE.md 8), for their sessions to send. A picture is drawn
/// again when what it shows changes - a value, a controller going offline, a
/// wish still open - at most once in Screens:DrawEverySeconds; at once when
/// the person chooses what it shows or changes a dashboard, and when the
/// controller comes online or takes a new wiring, and when its session finds
/// that its firmware holds a screen for the display (what only the server knows
/// for it is made then); at each new minute when it tells the time; and every
/// Screens:GraphEveryMinutes for its history. A
/// picture that comes out the same as the last is no news: only a new one is
/// sent to the display.
/// </summary>
public sealed class ScreenWorker : BackgroundService
{
    /// <summary>A picture that could not be drawn is tried again this much later.</summary>
    public static readonly TimeSpan FailurePause = TimeSpan.FromMinutes(1);

    private readonly UdpGateway _gateway;
    private readonly ScreenDrawer _drawer;
    private readonly ScreenFrames _frames;
    private readonly Catalog _catalog;
    private readonly IThings _things;
    private readonly LiveHub _live;
    private readonly IClock _clock;
    private readonly ScreensOptions _options;
    private readonly ILogger<ScreenWorker> _log;

    // The marks the news leaves, under the lock: displays whose values changed, displays to draw at once,
    // owners whose dashboards changed, controllers to read again from the database.
    private readonly object _lock = new();
    private readonly HashSet<(Guid Thing, string Device)> _changed = new();
    private readonly HashSet<(Guid Thing, string Device)> _atOnce = new();
    private readonly HashSet<Guid> _owners = new();
    private readonly HashSet<Guid> _reload = new();

    // Only the drawing loop touches these: the controllers online as read from the database, and the pictures that failed.
    private readonly Dictionary<Guid, Thing> _known = new();
    private readonly Dictionary<(Guid Thing, string Device), DateTimeOffset> _failed = new();
    private DateTimeOffset _lastProblem = DateTimeOffset.MinValue;

    public ScreenWorker(UdpGateway gateway, ScreenDrawer drawer, ScreenFrames frames, Catalog catalog, IThings things, LiveHub live, IClock clock,
                        IOptions<ScreensOptions> options, ILogger<ScreenWorker> log)
    {
        _gateway = gateway;
        _drawer = drawer;
        _frames = frames;
        _catalog = catalog;
        _things = things;
        _live = live;
        _clock = clock;
        _options = options.Value;
        _log = log;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(Listen(stoppingToken), DrawLoop(stoppingToken));

    private async Task Listen(CancellationToken stop)
    {
        using LiveSubscription news = _live.Subscribe(null);
        try
        {
            await foreach (LiveEvent e in news.Reader.ReadAllAsync(stop))
            {
                Note(e);
            }
        }
        catch (OperationCanceledException)
        {
            // the server stops
        }
    }

    private async Task DrawLoop(CancellationToken stop)
    {
        using PeriodicTimer timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                try
                {
                    await Round(stop);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // The database does not answer, say: said once a minute, tried again every second.
                    DateTimeOffset now = _clock.UtcNow;
                    if (now - _lastProblem >= FailurePause)
                    {
                        _lastProblem = now;
                        _log.LogError(e, "the displays' pictures could not be drawn");
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the server stops
        }
    }

    /// <summary>What a piece of news changes on the displays.</summary>
    public void Note(LiveEvent e)
    {
        switch (e.Kind)
        {
            case LiveKind.Value:
            case LiveKind.Wish:
                MarkShowing(ScreenFrames.ValueKey(e.ThingId, e.Driver, e.Name));
                break;
            case LiveKind.Offline:
                MarkShowing(ScreenFrames.ThingKey(e.ThingId));
                break;
            case LiveKind.Online:
            case LiveKind.WiringTaken:
                // Its own displays: read again (a new wiring may have others) and drawn at once.
                MarkShowing(ScreenFrames.ThingKey(e.ThingId));
                lock (_lock)
                {
                    _reload.Add(e.ThingId);
                }

                break;
            case LiveKind.Removed:
                _frames.ForgetAllBut(e.ThingId, Array.Empty<string>());
                break;
            case LiveKind.Screen when e.Name == LiveScreen.Set:
                lock (_lock)
                {
                    _atOnce.Add((e.ThingId, e.Driver));
                }

                break;
            case LiveKind.Dashboard:
                lock (_lock)
                {
                    _owners.Add(e.OwnerId);
                }

                break;
        }
    }

    /// <summary>The displays whose last picture shows this value or controller.</summary>
    private void MarkShowing(string key)
    {
        List<(Guid, string)> marks = _frames.All.Where(d => d.Shows.Contains(key)).Select(d => (d.ThingId, d.DeviceId)).ToList();
        if (marks.Count == 0)
        {
            return;
        }

        lock (_lock)
        {
            foreach ((Guid, string) m in marks)
            {
                _changed.Add(m);
            }
        }
    }

    /// <summary>One round: each display of each controller online whose picture is due is drawn again.</summary>
    public async Task Round(CancellationToken stop = default)
    {
        HashSet<Guid> reload;
        HashSet<(Guid, string)> atOnce;
        HashSet<Guid> owners;
        lock (_lock)
        {
            reload = new HashSet<Guid>(_reload);
            atOnce = new HashSet<(Guid, string)>(_atOnce);
            owners = new HashSet<Guid>(_owners);
            _reload.Clear();
            _atOnce.Clear();
            _owners.Clear();
        }

        foreach (Guid id in reload)
        {
            _known.Remove(id);
        }

        HashSet<Guid> online = new HashSet<Guid>();
        foreach (BoardSession s in _gateway.Table.All)
        {
            stop.ThrowIfCancellationRequested();
            online.Add(s.ThingId);
            Thing? thing = await Known(s.ThingId);
            if (thing is null)
            {
                continue;
            }

            // The copy was read when it came online; its picture says online as long as its session hears it.
            thing.Heard(s.LastHeard);
            IReadOnlyList<Display> displays = Display.Of(_catalog, thing.Wiring);
            if (reload.Contains(thing.Id))
            {
                _frames.ForgetAllBut(thing.Id, displays.Select(d => d.Device.Id).ToList());
            }

            if (thing.WiringCrc != thing.BoardWiringCrc)
            {
                // Its displays are those of the wiring it runs: they are drawn once it takes this one.
                continue;
            }

            foreach (Display d in displays)
            {
                bool now = reload.Contains(thing.Id) || atOnce.Contains((thing.Id, d.Device.Id)) || owners.Contains(thing.OwnerId);
                if (now || Due(thing.Id, d))
                {
                    await Draw(thing, d);
                }
            }
        }

        foreach (Guid id in _known.Keys.Where(k => !online.Contains(k)).ToList())
        {
            // Offline: read again when it is back (its pictures stay, for the panel).
            _known.Remove(id);
        }
    }

    private async Task<Thing?> Known(Guid thingId)
    {
        if (_known.TryGetValue(thingId, out Thing? thing))
        {
            return thing;
        }

        thing = await _things.ById(thingId);
        if (thing is not null)
        {
            _known[thingId] = thing;
        }

        return thing;
    }

    private bool Due(Guid thingId, Display d)
    {
        DateTimeOffset now = _clock.UtcNow;
        if (_failed.TryGetValue((thingId, d.Device.Id), out DateTimeOffset failed) && now - failed < FailurePause)
        {
            return false;
        }

        DrawnScreen? drawn = _frames.Drawn(thingId, d.Device.Id);
        if (drawn is null || drawn.Frame.Width != d.Width || drawn.Frame.Height != d.Height)
        {
            return true;
        }

        if (drawn.Build is { Values: null } && _frames.Drawing(thingId, d.Device.Id) is { Built: true })
        {
            return true;
        }

        bool changed;
        lock (_lock)
        {
            changed = _changed.Contains((thingId, d.Device.Id));
        }

        return (changed && now - drawn.At >= _options.DrawEvery)
               || (drawn.Clocked && Minute(drawn.At) != Minute(now))
               || now - drawn.At >= _options.GraphEvery;
    }

    private static long Minute(DateTimeOffset at) => at.UtcTicks / TimeSpan.TicksPerMinute;

    private async Task Draw(Thing thing, Display d)
    {
        (Guid, string) key = (thing.Id, d.Device.Id);
        uint before = _frames.Drawn(thing.Id, d.Device.Id)?.Frame.Crc ?? 0;
        lock (_lock)
        {
            _changed.Remove(key);
        }

        try
        {
            DrawnScreen drawn = await _drawer.Draw(thing, d);
            _failed.Remove(key);
            if (drawn.Frame.Crc != before)
            {
                _live.Publish(new LiveEvent(LiveKind.Screen, thing.OwnerId, thing.Id, d.Device.Id, LiveScreen.Drawn, drawn.Frame.Crc.ToString("x8"),
                                            drawn.At));
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _failed[key] = _clock.UtcNow;
            _log.LogError(e, "controller {Thing}: the picture of its display {Device} could not be drawn", thing.Id, d.Device.Id);
        }
    }
}
