using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// My controller's screens as a firmware holds them (docs/ARCHITECTURE.md
/// 11.4, docs/PROTOCOL.md 8): GET /api/things/{id}/screens/{device}/built.bin
/// - one display's screen, its layout and then its settings as they stand,
/// for a controller on a PC (firmware/pc: owlpc --screen); GET
/// /api/things/{id}/screens/build.h - the C header of all its displays'
/// screens, which a build takes in place of the firmware's own empty one
/// (firmware/BUILD.BAT, OWL_BUILT). Drawn now when the picture is not fresh,
/// as for the picture.
/// </summary>
public sealed class GetScreenBuild
{
    public static readonly Error CannotLayOut =
        new(Errors.TooBig, $"A controller lays out a screen of 1 to {BuiltScreens.MaxTiles} tiles on a grid of at most 255 by 255: this one is not.");

    public static readonly Error NoScreens = new(Errors.NotFound, "That controller has no display a firmware can draw itself.");

    private readonly Accounts _accounts;
    private readonly Catalog _catalog;
    private readonly IScreens _screens;
    private readonly ScreenFrames _frames;
    private readonly ScreenDrawer _drawer;

    public GetScreenBuild(Accounts accounts, Catalog catalog, IScreens screens, ScreenFrames frames, ScreenDrawer drawer)
    {
        _accounts = accounts;
        _catalog = catalog;
        _screens = screens;
        _frames = frames;
        _drawer = drawer;
    }

    public async Task<Result<byte[]>> Blob(Authed me, Guid id, string device)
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
        return build is null ? CannotLayOut : Result<byte[]>.Success(BuiltScreens.Blob(build));
    }

    public async Task<Result<string>> Header(Authed me, Guid id)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        List<ScreenBuild> builds = new List<ScreenBuild>();
        foreach (Display d in Display.Of(_catalog, t.Wiring))
        {
            if (builds.Count < BuiltScreens.MaxScreens && (await Drawn(t, d)).Build is { } build)
            {
                builds.Add(build);
            }
        }

        return builds.Count == 0 ? NoScreens : Result<string>.Success(BuiltScreens.Header(builds));
    }

    private async Task<DrawnScreen> Drawn(Thing t, Display d)
    {
        Screen? screen = await _screens.Get(t.Id, d.Device.Id);
        DrawnScreen? drawn = _frames.Drawn(t.Id, d.Device.Id);
        if (drawn is null || !GetScreenPicture.Current(drawn, screen, d, _accounts.Now))
        {
            drawn = await _drawer.Draw(t, d);
        }

        return drawn;
    }
}
