using System.Globalization;
using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// POST /api/things/{id}/screens/{device}/draft {name, columns, tiles}: one display's screen with a draft
/// of its dashboard, as its controller would draw it (ScreenDraft) - for the panel's screen editor, which
/// draws it with the screen's twin before anything is kept (docs/ARCHITECTURE.md 11.4: seen before it is
/// written). The draft keeps the rules a saved dashboard keeps (DashboardCheck: 400 bad_dashboard with the
/// first problem), and a display lays out BuiltScreens.MaxTiles tiles at most - but a tile whose value is
/// gone is drawn as the display draws a saved one, and said in Gone: a screen saved before its value went
/// opens in the editor, and a save refuses it until the tile is chosen again. Nothing is saved, drawn for
/// the display or sent to its controller. A person's own controller; another's is "not found".
/// </summary>
public sealed class DraftScreen
{
    private readonly Accounts _accounts;
    private readonly Catalog _catalog;
    private readonly IScreens _screens;
    private readonly ScreenFrames _frames;
    private readonly ScreenDrawer _drawer;
    private readonly ThingsOptions _things;

    public DraftScreen(Accounts accounts, Catalog catalog, IScreens screens, ScreenFrames frames, ScreenDrawer drawer, IOptions<ThingsOptions> things)
    {
        _accounts = accounts;
        _catalog = catalog;
        _screens = screens;
        _frames = frames;
        _drawer = drawer;
        _things = things.Value;
    }

    public async Task<Result<ScreenDraft>> Handle(Authed me, Guid id, string device, DashboardRequest r)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        Display? d = Display.Find(_catalog, t.Wiring, device);
        if (d is null)
        {
            return SetScreen.NoSuchDisplay;
        }

        Dictionary<Guid, Thing> things = (await _accounts.Things.ListOf(me.User.Id)).ToDictionary(x => x.Id);
        ILookup<Guid, ThingProperty> properties = (await _accounts.Things.PropertiesOf(me.User.Id)).ToLookup(p => p.ThingId);
        DashboardChecked c = DashboardCheck.Check(r, things, properties, _things.KeepReadingsDays * 24, keepGone: true);
        if (!c.Ok)
        {
            return DashboardViews.Bad(c.Problem!);
        }

        if (c.Tiles.Count > BuiltScreens.MaxTiles)
        {
            return DashboardViews.Bad($"A display lays out {BuiltScreens.MaxTiles} tiles at most: this screen has {c.Tiles.Count}.");
        }

        DateTimeOffset now = _accounts.Now;
        Dashboard draft = Dashboard.Make(Guid.Empty, me.User.Id, c.Name, c.Columns, c.Tiles, now);
        string zone = (await _screens.Get(t.Id, d.Device.Id))?.TimeZone ?? Screen.DefaultTimeZone;
        ScreenBuild? build = await _drawer.Draft(t, d, draft, zone);
        if (build is null)
        {
            return GetScreenBuild.CannotLayOut;
        }

        ScreenDrawing? drawing = _frames.Drawing(t.Id, d.Device.Id);
        string? held = drawing is null ? null : drawing.Built ? Hex(drawing.Key) : "";
        return Result<ScreenDraft>.Success(new ScreenDraft(WiringBytes.Of(t.Wiring), BuiltScreens.Blob(build), build.Values ?? Array.Empty<byte>(),
                                                           build.Histories ?? Array.Empty<byte>(), properties[t.Id].Select(ThingViews.Of).ToList(),
                                                           t.IsOnline(now, _things.Online), now, Hex(build.Key), held, c.Gone));
    }

    private static string Hex(uint key) => key.ToString("x8", CultureInfo.InvariantCulture);
}
