using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Tests;

// A person's dashboards (docs/ARCHITECTURE.md 7): pages of tiles on a grid,
// each tile a value of one of their controllers, a text or a clock. The rules
// are DashboardCheck's; another person's dashboard is not found.

public class DashboardTests
{
    [Fact]
    public async Task A_new_dashboard_is_empty_four_columns_wide_and_listed()
    {
        Rig r = await Ready();
        DashboardView d = (await r.Add.Handle(r.Me, new NewDashboardRequest("  Hall  "))).Value!;
        Assert.Equal("Hall", d.Name);
        Assert.Equal(Dashboard.DefaultColumns, d.Columns);
        Assert.Empty(d.Tiles);
        Assert.Equal(1, d.Rows);
        DashboardView listed = Assert.Single((await r.List.Handle(r.Me)).Value!);
        Assert.Equal(d.Id, listed.Id);
        Assert.Equal(Errors.BadDashboard, (await r.Add.Handle(r.Me, new NewDashboardRequest("   "))).Error?.Code);
    }

    [Fact]
    public async Task A_person_has_a_limited_number_of_dashboards()
    {
        Rig r = await Ready();
        for (int i = 0; i < Dashboard.MaxPerPerson; i++)
        {
            Assert.True((await r.Add.Handle(r.Me, new NewDashboardRequest($"Page {i}"))).Ok);
        }

        Assert.Equal(Errors.TooMany, (await r.Add.Handle(r.Me, new NewDashboardRequest("One more"))).Error?.Code);
    }

    [Fact]
    public async Task Another_persons_dashboard_is_not_found()
    {
        Rig r = await Ready();
        DashboardView d = (await r.Add.Handle(r.Me, new NewDashboardRequest("Hall"))).Value!;
        (User _, string otherToken) = await r.H.Person("other@example.com");
        Authed other = await r.H.Authed(otherToken);
        Assert.Equal(Errors.NotFound, (await r.Get.Handle(other, d.Id)).Error?.Code);
        Assert.Equal(Errors.NotFound, (await r.Save.Handle(other, d.Id, new DashboardRequest("Mine now", 4, null))).Error?.Code);
        Assert.Equal(Errors.NotFound, (await r.Delete.Handle(other, d.Id)).Error?.Code);
        Assert.Empty((await r.List.Handle(other)).Value!);
        Assert.Equal("Hall", (await r.Get.Handle(r.Me, d.Id)).Value!.Name);
    }

    [Fact]
    public async Task A_saved_dashboard_keeps_its_tiles_in_reading_order_and_tells_the_persons_pages()
    {
        Rig r = await Ready();
        DashboardView d = (await r.Add.Handle(r.Me, new NewDashboardRequest("Hall"))).Value!;
        using LiveSubscription live = r.H.Live.Subscribe(r.Me.User.Id);
        DashboardRequest asked = new DashboardRequest("Hall", 4, new[]
        {
            Tile(TileKind.Graph, 0, 1, 4, 2, "temperature", hours: 168),
            Tile(TileKind.Value, 0, 0, 1, 1, "temperature"),
            new TileRequest(TileKind.Clock, 3, 0, 1, 1, null, null, null, null, null, null, null),
            new TileRequest(TileKind.Text, 1, 0, 2, 1, "The hall", null, null, null, null, null, null),
        });

        DashboardView saved = (await r.Save.Handle(r.Me, d.Id, asked)).Value!;
        Assert.Equal(new[] { TileKind.Value, TileKind.Text, TileKind.Clock, TileKind.Graph }, saved.Tiles.Select(t => t.Kind));
        Assert.Equal(3, saved.Rows);
        TileView graph = saved.Tiles[3];
        Assert.Equal(r.Thing.Thing.Id, graph.Thing);
        Assert.Equal(168, graph.Hours);
        Assert.Null(saved.Tiles[1].Thing);                                      // a text names no value
        Assert.Equal(4, (await r.Get.Handle(r.Me, d.Id)).Value!.Tiles.Count);
        LiveEvent told = Assert.Single(Drain(live), e => e.Kind == LiveKind.Dashboard);
        Assert.Equal(d.Id.ToString(), told.Value);
        Assert.Equal("saved", told.Name);

        Assert.True((await r.Delete.Handle(r.Me, d.Id)).Ok);
        Assert.Equal("removed", Assert.Single(Drain(live), e => e.Kind == LiveKind.Dashboard).Name);
        Assert.Equal(Errors.NotFound, (await r.Get.Handle(r.Me, d.Id)).Error?.Code);
    }

    [Fact]
    public async Task Tiles_off_the_grid_or_on_each_other_are_refused_with_their_number()
    {
        Rig r = await Ready();
        DashboardView d = (await r.Add.Handle(r.Me, new NewDashboardRequest("Hall"))).Value!;
        string? off = (await r.Save.Handle(r.Me, d.Id, new DashboardRequest("Hall", 4, new[]
        {
            Tile(TileKind.Value, 0, 0, 1, 1, "temperature"),
            Tile(TileKind.Value, 3, 0, 2, 1, "humidity"),
        }))).Error?.Message;
        Assert.StartsWith("Tile 2 is off the grid", off);
        // so far off that its X and its width overflow a sum: refused the same, not a crash
        foreach (TileRequest far in new[] { Tile(TileKind.Value, int.MaxValue - 1, 0, 5, 1, "temperature"), Tile(TileKind.Value, 0, int.MaxValue, 1, 2, "temperature") })
        {
            Result<DashboardView> huge = await r.Save.Handle(r.Me, d.Id, new DashboardRequest("Hall", 4, new[] { far }));
            Assert.StartsWith("Tile 1 is off the grid", huge.Error?.Message);
        }

        string? onTop =(await r.Save.Handle(r.Me, d.Id, new DashboardRequest("Hall", 4, new[]
        {
            Tile(TileKind.Graph, 0, 0, 2, 2, "temperature"),
            Tile(TileKind.Value, 1, 1, 1, 1, "humidity"),
        }))).Error?.Message;
        Assert.Equal("Tile 2 lies on another tile.", onTop);
        Assert.Equal(Errors.BadDashboard, (await r.Save.Handle(r.Me, d.Id, new DashboardRequest("Hall", Dashboard.MaxColumns + 1, null))).Error?.Code);
        Assert.Equal(Errors.BadDashboard, (await r.Save.Handle(r.Me, d.Id,
            new DashboardRequest("Hall", 4, new[] { new TileRequest("speedometer", 0, 0, 1, 1, null, null, null, null, null, null, null) }))).Error?.Code);
    }

    [Fact]
    public async Task A_tile_shows_a_value_of_the_persons_own_of_a_type_it_can_show()
    {
        Rig r = await Ready();
        DashboardView d = (await r.Add.Handle(r.Me, new NewDashboardRequest("Hall"))).Value!;

        async Task<string?> One(TileRequest t) => (await r.Save.Handle(r.Me, d.Id, new DashboardRequest("Hall", 4, new[] { t }))).Error?.Message;

        Assert.Null(await One(Tile(TileKind.Gauge, 0, 0, 1, 1, "temperature", min: -10, max: 40)));
        Assert.Null(await One(Tile(TileKind.Switch, 0, 0, 1, 1, "on", driver: "light")));
        Assert.Null(await One(Tile(TileKind.Graph, 0, 0, 2, 1, "on", driver: "light")));   // a switch's graph: the share it was on
        Assert.Null(await One(Tile(TileKind.Value, 0, 0, 1, 1, "state")));                 // a text as it is
        Assert.Contains("none of your controllers has", await One(Tile(TileKind.Value, 0, 0, 1, 1, "pressure")));
        Assert.Contains("a gauge shows a number", await One(Tile(TileKind.Gauge, 0, 0, 1, 1, "on", driver: "light", min: 0, max: 1)));
        Assert.Contains("its two ends", await One(Tile(TileKind.Gauge, 0, 0, 1, 1, "temperature")));
        Assert.Contains("its two ends", await One(Tile(TileKind.Gauge, 0, 0, 1, 1, "temperature", min: 40, max: 40)));
        Assert.Contains("not a text", await One(Tile(TileKind.Graph, 0, 0, 1, 1, "state")));
        Assert.Contains("1 to", await One(Tile(TileKind.Graph, 0, 0, 1, 1, "temperature", hours: 0)));
        Assert.Contains("lets you set", await One(Tile(TileKind.Switch, 0, 0, 1, 1, "temperature")));
        Assert.Contains("says something", await One(new TileRequest(TileKind.Text, 0, 0, 1, 1, "  ", null, null, null, null, null, null)));

        (User _, string otherToken) = await r.H.Person("other@example.com");
        ThingWithToken theirs = await r.H.Enrol(await r.H.Authed(otherToken), "Their kitchen");
        Assert.True((await r.H.Report(theirs.Token, new ReportedProperty("air", "temperature", "float", "read", "C", "20"))).Ok);
        Assert.Contains("none of your controllers has",
            await One(new TileRequest(TileKind.Value, 0, 0, 1, 1, null, theirs.Thing.Id, "air", "temperature", null, null, null)));
    }

    private sealed record Rig(Harness H, Authed Me, ThingWithToken Thing, ListDashboards List, GetDashboard Get, AddDashboard Add,
                              SaveDashboard Save, DeleteDashboard Delete);

    private TileRequest Tile(string kind, int x, int y, int w, int h, string name, string driver = "air",
                             double? min = null, double? max = null, int? hours = null) =>
        new(kind, x, y, w, h, null, _thing, driver, name, min, max, hours);

    private Guid _thing;

    private async Task<Rig> Ready()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken t = await h.Enrol(me);
        _thing = t.Thing.Id;
        Assert.True((await h.Report(t.Token,
            new ReportedProperty("air", "temperature", "float", "read", "C", "21.5"),
            new ReportedProperty("air", "humidity", "float", "read", "%", "45"),
            new ReportedProperty("air", "state", "text", "read", "", "ok"),
            new ReportedProperty("light", "on", "bool", "write", "", "false"))).Ok);
        return new Rig(h, me, t, new ListDashboards(h.Dashboards), new GetDashboard(h.Dashboards), new AddDashboard(h.A, h.Dashboards),
            new SaveDashboard(h.A, h.Dashboards, h.Screens, h.ThingsOptions), new DeleteDashboard(h.A, h.Dashboards));
    }

    private static List<LiveEvent> Drain(LiveSubscription news)
    {
        List<LiveEvent> got = new List<LiveEvent>();
        while (news.Reader.TryRead(out LiveEvent? e))
        {
            got.Add(e);
        }

        return got;
    }
}
