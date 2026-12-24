using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// GET /api/things/{id}/screens/{device}/twin: one display's screen as its controller has it, for the
/// panel's twin (ScreenTwin). Drawn now when the picture is not fresh, as for the picture, or when it was
/// drawn before its controller was found to hold the screen (it has none of the server's values yet, as the
/// screens' worker finds it); a screen a controller cannot lay out has no twin.
/// </summary>
public sealed class GetScreenTwin
{
    private readonly Accounts _accounts;
    private readonly Catalog _catalog;
    private readonly IScreens _screens;
    private readonly ScreenFrames _frames;
    private readonly ScreenDrawer _drawer;
    private readonly ThingsOptions _things;

    public GetScreenTwin(Accounts accounts, Catalog catalog, IScreens screens, ScreenFrames frames, ScreenDrawer drawer, IOptions<ThingsOptions> things)
    {
        _accounts = accounts;
        _catalog = catalog;
        _screens = screens;
        _frames = frames;
        _drawer = drawer;
        _things = things.Value;
    }

    public async Task<Result<ScreenTwin>> Handle(Authed me, Guid id, string device)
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

        ScreenBuild? build = (await Drawn(t, d)).Build;
        if (build is null)
        {
            return GetScreenBuild.CannotLayOut;
        }

        IReadOnlyList<ThingProperty> properties = await _accounts.Things.Properties(t.Id);
        DateTimeOffset now = _accounts.Now;
        return Result<ScreenTwin>.Success(new ScreenTwin(WiringBytes.Of(t.Wiring), BuiltScreens.Blob(build), build.Values ?? Array.Empty<byte>(),
                                                         build.Histories ?? Array.Empty<byte>(), properties.Select(ThingViews.Of).ToList(),
                                                         t.IsOnline(now, _things.Online), now));
    }

    private async Task<DrawnScreen> Drawn(Thing t, Display d)
    {
        Screen? screen = await _screens.Get(t.Id, d.Device.Id);
        DrawnScreen? drawn = _frames.Drawn(t.Id, d.Device.Id);
        if (drawn is null || !GetScreenPicture.Current(drawn, screen, d, _accounts.Now)
            || (drawn.Build is { Values: null } && _frames.Drawing(t.Id, d.Device.Id) is { Built: true }))
        {
            drawn = await _drawer.Draw(t, d);
        }

        return drawn;
    }
}
