using System.Globalization;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Protocol;
using Xunit;

namespace Owlos.Tests;

/// <summary>
/// The screen editor's draft (docs/ARCHITECTURE.md 11.4, DraftScreen): a display's screen with a dashboard
/// that is not saved, as its controller would draw it - checked as a saved dashboard is, kept nowhere.
/// </summary>
public class ScreenDraftTests
{
    private static TileRequest Value(ScreenTests.Rig rig, int x, int y, string title = "") =>
        new("value", x, y, 1, 1, title, rig.Thing.Id, "air", "temperature", null, null, null);

    private static TileRequest Graph(ScreenTests.Rig rig, int x, int y, int hours) =>
        new("graph", x, y, 1, 1, "", rig.Thing.Id, "air", "temperature", null, null, hours);

    private static string Hex(uint key) => key.ToString("x8", CultureInfo.InvariantCulture);

    /// <summary>The layout a controller would be built with for these tiles on the OLED: their kinds and places.</summary>
    private static byte[] Layout(int columns, int rows, params TileRequest[] tiles) =>
        BuiltScreens.Layout("oled1", columns, rows, tiles.Select(t => new PictureTile(t.Kind!, t.X, t.Y, t.W, t.H, "")).ToList());

    [Fact]
    public async Task A_draft_is_the_screen_its_controller_would_draw_and_nothing_of_it_is_kept()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        Guid board = await ScreenTests.Dashboard(rig, Value(rig, 0, 0));
        Assert.True((await rig.H.SetScreen().Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(board, "UTC"))).Ok);
        TileRequest[] tiles = { Value(rig, 0, 0, "Hall"), Graph(rig, 1, 0, 6) };

        Result<ScreenDraft> got = await rig.H.DraftScreen().Handle(rig.Me, rig.Thing.Id, "oled1", new DashboardRequest("Hall air", 2, tiles));

        Assert.True(got.Ok, got.Error?.Message);
        ScreenDraft d = got.Value!;
        byte[] layout = Layout(2, 1, tiles);
        Assert.Equal(layout, d.Screen.Take(layout.Length).ToArray());
        Assert.Equal(Hex(BuiltScreens.Key(layout)), d.Layout);
        Assert.Equal(WiringBytes.Of(rig.Thing.Wiring), d.Wiring);
        Assert.Equal(2, Skip(new WireReader(d.Histories), 5).U8());                       // the day under the value, the graph's 6 hours
        Assert.Empty(d.Values);                                                           // no other controller's value on it
        Assert.Contains(d.Properties, p => p.Driver == "air" && p.Name == "temperature" && p.Value == "21.5");
        Assert.Null(d.Held);                                                              // its controller has not said yet
        Assert.Equal(rig.H.Clock.UtcNow, d.Now);
        Dashboard kept = (await rig.H.Dashboards.ById(board))!;
        Assert.Equal(("Hall", 1), (kept.Name, kept.Tiles.Count));                         // the dashboard as it was saved
        Assert.Null(rig.H.Frames.Drawn(rig.Thing.Id, "oled1"));                           // nothing drawn for the display
    }

    [Fact]
    public async Task A_draft_says_whether_its_layout_is_the_one_the_controller_s_firmware_holds()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        TileRequest[] saved = { Value(rig, 0, 0), Graph(rig, 1, 0, 24) };
        uint built = BuiltScreens.Key(Layout(2, 1, saved));
        DraftScreen draft = rig.H.DraftScreen();
        rig.H.Frames.Draws(rig.Thing.Id, "oled1", new ScreenDrawing(true, true, built));

        ScreenDraft titled = (await draft.Handle(rig.Me, rig.Thing.Id, "oled1",
            new DashboardRequest("Hall", 2, new[] { Value(rig, 0, 0, "Air"), Graph(rig, 1, 0, 6) }))).Value!;
        ScreenDraft moved = (await draft.Handle(rig.Me, rig.Thing.Id, "oled1",
            new DashboardRequest("Hall", 2, new[] { Graph(rig, 0, 0, 24), Value(rig, 1, 0) }))).Value!;
        rig.H.Frames.Draws(rig.Thing.Id, "oled1", new ScreenDrawing(false, false));
        ScreenDraft none = (await draft.Handle(rig.Me, rig.Thing.Id, "oled1", new DashboardRequest("Hall", 2, saved))).Value!;

        Assert.Equal((Hex(built), Hex(built)), (titled.Layout, titled.Held));             // a title and a span are settings: no build
        Assert.NotEqual(moved.Held, moved.Layout);                                        // tiles that change places: another layout
        Assert.Equal(Hex(built), moved.Held);
        Assert.Equal("", none.Held);                                                      // a firmware with no screen of its own
    }

    [Fact]
    public async Task A_draft_keeps_a_dashboard_s_rules_and_a_display_s_and_is_mine_alone()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        (User _, string token) = await rig.H.Person("someone.else@example.com");
        Authed stranger = await rig.H.Authed(token);
        DraftScreen draft = rig.H.DraftScreen();
        DashboardRequest fine = new DashboardRequest("Hall", 2, new[] { Value(rig, 0, 0) });
        TileRequest gauge = new TileRequest("gauge", 0, 0, 1, 1, "", rig.Thing.Id, "air", "temperature", null, null, null);
        TileRequest[] many = Enumerable.Range(0, BuiltScreens.MaxTiles + 1)
            .Select(i => new TileRequest("text", i % 5, i / 5, 1, 1, $"Note {i + 1}", null, null, null, null, null, null)).ToArray();

        Result<ScreenDraft> ends = await draft.Handle(rig.Me, rig.Thing.Id, "oled1", new DashboardRequest("Hall", 2, new[] { gauge }));
        Result<ScreenDraft> crowded = await draft.Handle(rig.Me, rig.Thing.Id, "oled1", new DashboardRequest("Hall", 5, many));

        Assert.Equal(Errors.BadDashboard, ends.Error?.Code);
        Assert.StartsWith("Tile 1", ends.Error!.Message, StringComparison.Ordinal);
        Assert.Equal(Errors.BadDashboard, crowded.Error?.Code);
        Assert.Contains($"{BuiltScreens.MaxTiles} tiles at most", crowded.Error!.Message, StringComparison.Ordinal);
        Assert.Equal("not_found", (await draft.Handle(stranger, rig.Thing.Id, "oled1", fine)).Error?.Code);
        Assert.Equal("not_found", (await draft.Handle(rig.Me, rig.Thing.Id, "dht1", fine)).Error?.Code);
        Assert.True((await draft.Handle(rig.Me, rig.Thing.Id, "oled1", fine)).Ok);
    }

    [Fact]
    public async Task A_tile_whose_value_is_gone_is_drawn_as_its_display_draws_it_and_said_as_a_save_refuses_it()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        Guid board = await ScreenTests.Dashboard(rig, Value(rig, 0, 0));
        TileRequest noValue = new TileRequest("value", 1, 0, 1, 1, "", rig.Thing.Id, "air", "pressure", null, null, null);
        TileRequest noController = new TileRequest("gauge", 0, 1, 2, 1, "Shed", Guid.NewGuid(), "air", "temperature", 0, 40, null);
        TileRequest[] tiles = { Value(rig, 0, 0), noValue, noController };
        DraftScreen draft = rig.H.DraftScreen();

        Result<ScreenDraft> got = await draft.Handle(rig.Me, rig.Thing.Id, "oled1", new DashboardRequest("Hall", 2, tiles));
        Result<ScreenDraft> noEnds = await draft.Handle(rig.Me, rig.Thing.Id, "oled1",
            new DashboardRequest("Hall", 2, new[] { noController with { Min = null } }));
        Result<ScreenDraft> nothing = await draft.Handle(rig.Me, rig.Thing.Id, "oled1",
            new DashboardRequest("Hall", 2, new[] { noValue with { Thing = null } }));
        Result<DashboardView> save = await new SaveDashboard(rig.H.A, rig.H.Dashboards, rig.H.Screens, rig.H.ThingsOptions)
            .Handle(rig.Me, board, new DashboardRequest("Hall", 2, tiles));

        Assert.True(got.Ok, got.Error?.Message);
        string gone = "Tile 2 shows a value none of your controllers has: choose it again.";
        Assert.Equal(gone, got.Value!.Gone);                                              // the first of them, as a save says it
        byte[] layout = Layout(2, 2, tiles);
        Assert.Equal(layout, got.Value.Screen.Take(layout.Length).ToArray());           // all three on the screen
        Assert.NotEmpty(got.Value.Values);                                                // the other controller's: no longer here
        Assert.Equal((Errors.BadDashboard, gone), (save.Error?.Code, save.Error?.Message));
        Assert.Equal(Errors.BadDashboard, noEnds.Error?.Code);                           // what does not hang on the value is checked
        Assert.Contains("two ends", noEnds.Error!.Message, StringComparison.Ordinal);
        Assert.Equal(Errors.BadDashboard, nothing.Error?.Code);                          // a tile that names no value at all
        Assert.Null((await draft.Handle(rig.Me, rig.Thing.Id, "oled1", new DashboardRequest("Hall", 2, new[] { Value(rig, 0, 0) }))).Value!.Gone);
    }

    [Fact]
    public async Task An_empty_draft_is_drawn_as_an_empty_dashboard_is()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();

        Result<ScreenDraft> got = await rig.H.DraftScreen().Handle(rig.Me, rig.Thing.Id, "oled1",
            new DashboardRequest("Hall", 3, Array.Empty<TileRequest>()));

        Assert.True(got.Ok, got.Error?.Message);
        byte[] layout = BuiltScreens.Layout("oled1", 1, 1, new[] { new PictureTile(TileKind.Text, 0, 0, 1, 1, "") });
        Assert.Equal(layout, got.Value!.Screen.Take(layout.Length).ToArray());           // its name, and "No tiles yet."
    }

    /// <summary>The reader past so many bytes.</summary>
    private static WireReader Skip(WireReader r, int bytes)
    {
        for (int i = 0; i < bytes; i++)
        {
            r.U8();
        }

        return r;
    }
}
