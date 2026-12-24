using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// GET /api/things/{id}/screens/{device}/picture.png: the picture of my
/// display as a PNG - the very frame the server sends it, the latest one
/// drawn; drawn now when there is none yet, or it is older than Fresh or
/// than the screen's last change.
/// </summary>
public sealed class GetScreenPicture
{
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);

    private readonly Accounts _accounts;
    private readonly Catalog _catalog;
    private readonly IScreens _screens;
    private readonly ScreenFrames _frames;
    private readonly ScreenDrawer _drawer;
    private readonly IScreenPainter _painter;

    public GetScreenPicture(Accounts accounts, Catalog catalog, IScreens screens, ScreenFrames frames, ScreenDrawer drawer, IScreenPainter painter)
    {
        _accounts = accounts;
        _catalog = catalog;
        _screens = screens;
        _frames = frames;
        _drawer = drawer;
        _painter = painter;
    }

    public async Task<Result<byte[]>> Handle(Authed me, Guid id, string device)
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

        Screen? screen = await _screens.Get(t.Id, d.Device.Id);
        DrawnScreen? drawn = _frames.Drawn(t.Id, d.Device.Id);
        if (drawn is null || !Current(drawn, screen, d, _accounts.Now))
        {
            drawn = await _drawer.Draw(t, d);
        }

        return Result<byte[]>.Success(_painter.Png(drawn.Frame));
    }

    /// <summary>Drawn lately, for this size, from the screen as it is now.</summary>
    internal static bool Current(DrawnScreen drawn, Screen? screen, Display d, DateTimeOffset now)
    {
        if (now - drawn.At >= Fresh || drawn.Frame.Width != d.Width || drawn.Frame.Height != d.Height)
        {
            return false;
        }

        if (screen is null)
        {
            return drawn.DashboardId is null && drawn.TimeZone == Screen.DefaultTimeZone;
        }

        return drawn.At >= screen.Updated && drawn.DashboardId == screen.DashboardId && drawn.TimeZone == screen.TimeZone;
    }
}
