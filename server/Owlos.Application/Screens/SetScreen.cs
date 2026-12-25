using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// PUT /api/things/{id}/screens/{device} {dashboardId, timeZone}: what my
/// display shows - one of my dashboards, or the clock (null) - and where it
/// is. The display is drawn again at once (LiveKind.Screen) and sent to its
/// controller when it is online.
/// </summary>
public sealed class SetScreen
{
    public static readonly Error NoSuchDisplay = new(Errors.NotFound, "That controller has no such display.");
    public static readonly Error NoSuchDashboard = new(Errors.NotFound, "You have no such dashboard.");

    public static Error TooManyTiles(int tiles) =>
        new(Errors.BadDashboard, $"A display lays out {BuiltScreens.MaxTiles} tiles at most: this dashboard has {tiles}. Show a smaller one, or make it smaller.");

    private readonly Accounts _accounts;
    private readonly Catalog _catalog;
    private readonly IScreens _screens;
    private readonly IDashboards _dashboards;
    private readonly ScreenFrames _frames;
    private readonly ThingsOptions _things;

    public SetScreen(Accounts accounts, Catalog catalog, IScreens screens, IDashboards dashboards, ScreenFrames frames, IOptions<ThingsOptions> things)
    {
        _accounts = accounts;
        _catalog = catalog;
        _screens = screens;
        _dashboards = dashboards;
        _frames = frames;
        _things = things.Value;
    }

    public async Task<Result<ScreenView>> Handle(Authed me, Guid id, string device, ScreenRequest r)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        Display? d = Display.Find(_catalog, t.Wiring, device);
        if (d is null)
        {
            return NoSuchDisplay;
        }

        Screen? screen = await _screens.Get(t.Id, d.Device.Id);
        string zone = (r.TimeZone ?? "").Trim();
        if (zone.Length == 0)
        {
            // Not named: the one it keeps, even one this server no longer knows (the panel says so).
            zone = screen?.TimeZone ?? Screen.DefaultTimeZone;
        }
        else if (!ScreenZones.LooksRight(zone) || ScreenZones.Find(zone) is null)
        {
            return Fails.BadRequest("timeZone: a time zone this server knows, as GET /api/screens/zones lists them.");
        }

        if (r.DashboardId is { } boardId)
        {
            Dashboard? board = await _dashboards.ById(boardId);
            if (board is null || board.OwnerId != me.User.Id)
            {
                return NoSuchDashboard;
            }

            if (board.Tiles.Count > BuiltScreens.MaxTiles)
            {
                return TooManyTiles(board.Tiles.Count);
            }
        }

        DateTimeOffset now = _accounts.Now;
        if (screen is null)
        {
            screen = new Screen(t.Id, d.Device.Id, r.DashboardId, zone, now);
        }
        else
        {
            screen.Show(r.DashboardId, zone, now);
        }

        await _screens.Save(screen);
        _accounts.Live.Publish(new LiveEvent(LiveKind.Screen, t.OwnerId, t.Id, d.Device.Id, LiveScreen.Set, r.DashboardId?.ToString() ?? "", now));
        bool online = t.IsOnline(now, _things.Online);
        return Result<ScreenView>.Success(ScreenViews.Of(t, d, screen, _frames.Drawn(t.Id, d.Device.Id), _frames.Shown(t.Id, d.Device.Id),
                                                         _frames.Drawing(t.Id, d.Device.Id), online));
    }
}
