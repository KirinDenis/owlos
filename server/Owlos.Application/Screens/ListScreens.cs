using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>GET /api/screens: every display of all my controllers' wirings, by controller and in its wiring's order, with what each shows.</summary>
public sealed class ListScreens
{
    private readonly Accounts _accounts;
    private readonly Catalog _catalog;
    private readonly IScreens _screens;
    private readonly ScreenFrames _frames;
    private readonly ThingsOptions _things;

    public ListScreens(Accounts accounts, Catalog catalog, IScreens screens, ScreenFrames frames, IOptions<ThingsOptions> things)
    {
        _accounts = accounts;
        _catalog = catalog;
        _screens = screens;
        _frames = frames;
        _things = things.Value;
    }

    public async Task<Result<IReadOnlyList<ScreenView>>> Handle(Authed me)
    {
        DateTimeOffset now = _accounts.Now;
        List<ScreenView> views = new List<ScreenView>();
        foreach (Thing t in await _accounts.Things.ListOf(me.User.Id))
        {
            IReadOnlyList<Display> displays = Display.Of(_catalog, t.Wiring);
            if (displays.Count == 0)
            {
                continue;
            }

            Dictionary<string, Screen> screens = (await _screens.Of(t.Id)).ToDictionary(s => s.DeviceId);
            bool online = t.IsOnline(now, _things.Online);
            foreach (Display d in displays)
            {
                screens.TryGetValue(d.Device.Id, out Screen? screen);
                views.Add(ScreenViews.Of(t, d, screen, _frames.Drawn(t.Id, d.Device.Id), _frames.Shown(t.Id, d.Device.Id), _frames.Drawing(t.Id, d.Device.Id), online));
            }
        }

        return Result<IReadOnlyList<ScreenView>>.Success(views);
    }
}
