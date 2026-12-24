using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.FakeBoard;
using Owlos.Protocol;
using Owlos.Server.Boards;

namespace Owlos.Tests;

/// <summary>
/// A screen the controller draws itself (docs/ARCHITECTURE.md 11.2, 11.4;
/// docs/PROTOCOL.md 8): its layout built into the firmware, its settings
/// sent as the wiring is, and the server's frames only when it was laid out
/// again since the build.
/// </summary>
public class BuiltScreenTests
{
    // The same bytes as firmware/pc/test.c's: what this side writes, the C side reads.
    private const string SharedLayout = "01036c636402020200000002010500010201";
    private const string SharedSettings = "0105b45987100e00000000000000000000100e000004486f6d650204526f6f6d0107636c696d6174650b74656d70657261" +
                                          "74757265000000000000000000000000000000000000000000000000";

    [Fact]
    public void A_screen_s_layout_and_settings_are_the_bytes_the_firmware_reads()
    {
        PictureTile[] tiles = { new PictureTile(TileKind.Value, 0, 0, 2, 1, "Room"), new PictureTile(TileKind.Clock, 0, 1, 2, 1, "") };
        byte[] layout = BuiltScreens.Layout("lcd", 2, 2, tiles);
        uint key = BuiltScreens.Key(layout);
        byte[] settings = BuiltScreens.Settings(key, new ZoneClock(3600, 0, 3600), "Home", new[]
        {
            new TileSetting("Room", TileSource.Own, "climate", "temperature", 0, 0, 0),
            new TileSetting("", TileSource.None, "", "", 0, 0, 0),
        });

        Assert.Equal(SharedLayout, Convert.ToHexString(layout).ToLowerInvariant());
        Assert.Equal(0x8759b405u, key);
        Assert.Equal(SharedSettings, Convert.ToHexString(settings).ToLowerInvariant());
        Assert.Equal(0xf176666du, Crc32.Of(settings));
    }

    // A screen with other controllers' values on it, its values and its histories (docs/PROTOCOL.md 8.2, 8.3), as firmware/pc/test.c reads
    // them: made by an encoder of the protocol's text apart from this C#, so the two sides do not only agree with themselves.
    private const string NewsLayout = "01036c63640202040000000101010100010103000101010201010101";
    private const string NewsSettings = "0179e33be80000000000000000000000000000000004486f6d650404526f6f6d0107636c696d6174650b74656d706572617475726500" +
                                        "000000000000000000034f75740200000000a0c10000204200000448616c6c0200000000000000000000000004476f6e650200000000" +
                                        "0000000000000600";
    private const string NewsValues = "01b3046c1b030101020b74656d7065726174757265014300006040807ea860ba010000020003066d6f74696f6e000100000000000000" +
                                      "000303000000000000000000000000";
    private const string NewsHistories = "01b3046c1b0200008051010060006ddf60ba010000025e0000ac410000a8410000b0415f0000b0410000ac410000b44102018051010060" +
                                         "006ddf60ba010000015f0000803e000000000000803f";

    [Fact]
    public void A_screen_s_other_values_and_histories_are_the_bytes_the_firmware_reads()
    {
        PictureTile[] tiles =
        {
            new PictureTile(TileKind.Value, 0, 0, 1, 1, "Room"), new PictureTile(TileKind.Gauge, 1, 0, 1, 1, "Out"),
            new PictureTile(TileKind.Switch, 0, 1, 1, 1, "Hall"), new PictureTile(TileKind.Graph, 1, 1, 1, 1, "Gone"),
        };
        byte[] layout = BuiltScreens.Layout("lcd", 2, 2, tiles);
        byte[] settings = BuiltScreens.Settings(BuiltScreens.Key(layout), new ZoneClock(0, 0, 0), "Home", new[]
        {
            new TileSetting("Room", TileSource.Own, "climate", "temperature", 0, 0, 0),
            new TileSetting("Out", TileSource.Other, "", "", -20, 40, 0),
            new TileSetting("Hall", TileSource.Other, "", "", 0, 0, 0),
            new TileSetting("Gone", TileSource.Other, "", "", 0, 0, 6),
        });
        uint crc = Crc32.Of(settings);
        DateTimeOffset end = DateTimeOffset.FromUnixTimeMilliseconds(1_900_000_800_000);     // a whole step of 900 s
        byte[] values = BuiltScreens.Values(crc, new[]
        {
            new OtherValue(1, OtherState.Offline, PropertyType.Float, "temperature", "C", "3.5", end.AddHours(-1)),
            new OtherValue(2, OtherState.Live, PropertyType.Bool, "motion", "", "true", end),
            new OtherValue(3, OtherState.NoController, PropertyType.Text, "", "", "", end),
        });
        byte[] histories = BuiltScreens.Histories(crc, new[]
        {
            new TileHistory(0, false, 86400, 96, end, new[]
            {
                new ReadingStep("climate", "temperature", 95, 22, 21.5, 22.5, 3), new ReadingStep("climate", "temperature", 94, 21.5, 21, 22, 3),
            }),
            new TileHistory(2, true, 86400, 96, end, new[] { new ReadingStep("pir", "motion", 95, 0.25, 0, 1, 4) }),
        });

        Assert.Equal(NewsLayout, Hex(layout));
        Assert.Equal(NewsSettings, Hex(settings));
        Assert.Equal(0x1b6c04b3u, crc);
        Assert.Equal(NewsValues, Hex(values));
        Assert.Equal(NewsHistories, Hex(histories));
    }

    [Fact]
    public async Task For_a_controller_that_holds_its_screen_the_other_values_and_whole_steps_of_history_are_made()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        ThingWithToken other = await rig.H.Enrol(rig.Me, "Garden");
        Assert.True((await rig.H.Report(other.Token, new ReportedProperty("out", "temperature", "float", "read", "C", "3.5"))).Ok);
        Guid board = await ScreenTests.Dashboard(rig,
            new TileRequest("value", 0, 0, 1, 1, "Hall", rig.Thing.Id, "air", "temperature", null, null, null),
            new TileRequest("gauge", 1, 0, 1, 1, "Out", other.Thing.Id, "out", "temperature", -20, 40, null),
            new TileRequest("graph", 0, 1, 2, 1, "Out, 6 h", other.Thing.Id, "out", "temperature", null, null, 6));
        Assert.True((await rig.H.SetScreen().Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(board, "UTC"))).Ok);
        Display oled = Display.Find(Harness.Catalog, rig.Thing.Wiring, "oled1")!;
        // 12:00 UTC is a whole step of both histories (15 minutes of the day's, 3 of the graph's): the reports at 12:00 are in the step
        // still open, which does not go
        DateTimeOffset noon = rig.H.Clock.UtcNow;
        await rig.H.Readings.Add(new[]
        {
            new Reading(0, rig.Thing.Id, "air", "temperature", noon.AddMinutes(-20), 21.0),
            new Reading(0, other.Thing.Id, "out", "temperature", noon.AddMinutes(-7), 3.0),
            new Reading(0, other.Thing.Id, "out", "temperature", noon.AddMinutes(-2), 4.0),
        });
        rig.H.Clock.Advance(TimeSpan.FromSeconds(30));

        ScreenBuild plain = (await rig.H.ScreenDrawer().Draw(rig.Thing, oled)).Build!;
        rig.H.Frames.Draws(rig.Thing.Id, "oled1", new ScreenDrawing(true, true));        // its session found the firmware holds a screen
        ScreenBuild built = (await rig.H.ScreenDrawer().Draw(rig.Thing, oled)).Build!;

        Assert.Null(plain.Values);
        Assert.Equal(plain.SettingsCrc, built.SettingsCrc);
        WireReader v = new WireReader(built.Values!);
        Assert.Equal((1, built.SettingsCrc, 2), (v.U8(), v.U32(), v.U8()));
        Assert.Equal((1, OtherState.Live, 2, "temperature", "C", 3.5f, 0ul), (v.U8(), v.U8(), v.U8(), v.Str8(), v.Str8(), v.F32(), v.U64()));
        Assert.Equal((2, OtherState.Live, 2, "temperature", "C", 3.5f, 0ul), (v.U8(), v.U8(), v.U8(), v.Str8(), v.Str8(), v.F32(), v.U64()));
        Assert.True(v.AtEnd);
        WireReader h = new WireReader(built.Histories!);
        Assert.Equal((1, built.SettingsCrc, 2), (h.U8(), h.U32(), h.U8()));
        Assert.Equal((0, 0, 86400u, 96, (ulong)noon.ToUnixTimeMilliseconds(), 1), (h.U8(), h.U8(), h.U32(), h.U8(), h.U64(), h.U8()));
        Assert.Equal((94, 21f), (h.U8(), h.F32()));                                       // 11:40 is in 11:30 to 11:45
        h.F32();
        h.F32();
        Assert.Equal((2, 0, 21600u, 120, (ulong)noon.ToUnixTimeMilliseconds(), 2), (h.U8(), h.U8(), h.U32(), h.U8(), h.U64(), h.U8()));
        Assert.Equal((117, 3f, 3f, 3f), (h.U8(), h.F32(), h.F32(), h.F32()));             // 11:53 is in 11:51 to 11:54
        Assert.Equal((119, 4f, 4f, 4f), (h.U8(), h.F32(), h.F32(), h.F32()));             // 11:58 in the last step closed
        Assert.True(h.AtEnd);
        Assert.Equal(Crc32.Of(built.Values!), built.ValuesCrc);
        Assert.Equal(Crc32.Of(built.Histories!), built.HistoriesCrc);

        // Drawn again within Screens:GraphEveryMinutes: the same histories, however the steps went on. Past it, they are counted again: the
        // step of the reports at 12:00 is closed now, and the other controller, silent since, is offline - its value goes with its time.
        rig.H.Clock.Advance(TimeSpan.FromMinutes(4));
        ScreenBuild again = (await rig.H.ScreenDrawer().Draw(rig.Thing, oled)).Build!;
        rig.H.Clock.Advance(TimeSpan.FromMinutes(2));
        ScreenBuild later = (await rig.H.ScreenDrawer().Draw(rig.Thing, oled)).Build!;

        Assert.Equal(built.HistoriesCrc, again.HistoriesCrc);
        Assert.Equal(built.HistoriesAt, again.HistoriesAt);
        Assert.NotEqual(built.ValuesCrc, again.ValuesCrc);
        WireReader offline = new WireReader(again.Values!);
        offline.U8();
        offline.U32();
        offline.U8();
        Assert.Equal((1, OtherState.Offline, 2, "temperature", "C", 3.5f, (ulong)noon.ToUnixTimeMilliseconds()),
                     (offline.U8(), offline.U8(), offline.U8(), offline.Str8(), offline.Str8(), offline.F32(), offline.U64()));
        WireReader graph = new WireReader(later.Histories!);
        graph.U8();
        graph.U32();
        graph.U8();
        Assert.Equal((0, 1), (graph.U8(), Skip(graph, 14).U8()));                         // the day's: still the one step
        Skip(graph, 13);
        Assert.Equal((2, 3), (graph.U8(), Skip(graph, 14).U8()));                         // the graph's: three steps now
        Assert.Equal(115, graph.U8());
        Skip(graph, 12 + 13);
        Assert.Equal((118, 3.5f), (graph.U8(), graph.F32()));                             // 12:00 is in 12:00 to 12:03, closed at 12:06
    }

    [Fact]
    public void A_title_is_cut_at_a_letter_and_a_screen_a_controller_cannot_lay_out_has_no_build()
    {
        string accents = new string('\u00e9', 40);                     // 80 bytes of UTF-8
        PictureTile[] many = Enumerable.Range(0, 25).Select(i => new PictureTile(TileKind.Text, i % 5, i / 5, 1, 1, "")).ToArray();

        Assert.Equal(new string('\u00e9', 31), BuiltScreens.Cut(accents, BuiltScreens.MaxTitle));
        Assert.Equal("Hall", BuiltScreens.Cut("Hall", BuiltScreens.MaxTitle));
        Assert.True(BuiltScreens.Fits(5, 5, many[..24]));
        Assert.False(BuiltScreens.Fits(5, 5, many));
        Assert.False(BuiltScreens.Fits(256, 1, many[..1]));
        Assert.False(BuiltScreens.Fits(1, 1, Array.Empty<PictureTile>()));
    }

    [Fact]
    public void The_clock_knows_its_next_change_to_the_second_and_a_zone_with_none_says_none()
    {
        TimeZoneInfo berlin = ScreenZones.Of("Europe/Berlin");

        ZoneClock winter = ZoneClock.Of(berlin, new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero));
        ZoneClock utc = ZoneClock.Of(TimeZoneInfo.Utc, ScreenTests.Noon);

        Assert.Equal(3600, winter.Offset);
        Assert.Equal(new DateTimeOffset(2026, 3, 29, 1, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), winter.Change);
        Assert.Equal(7200, winter.After);
        Assert.Equal(new ZoneClock(0, 0, 0), utc);
    }

    [Fact]
    public void The_header_of_no_screens_is_the_firmware_s_own_and_a_screen_s_holds_its_blob()
    {
        string own = File.ReadAllText(Path.Combine(Root(), "firmware", "main", "built", "built_screens.h")).Replace("\r\n", "\n");
        byte[] layout = Convert.FromHexString(SharedLayout);
        ScreenBuild build = new ScreenBuild(layout, BuiltScreens.Key(layout), Convert.FromHexString(SharedSettings), 0xf176666du);

        string one = BuiltScreens.Header(new[] { build });

        Assert.Equal(own, BuiltScreens.Header(Array.Empty<ScreenBuild>()));
        Assert.Contains("#define OWL_BUILT_SCREENS 1\n", one);
        Assert.Contains("/* key 8759b405, 95 bytes */", one);
        Assert.Contains("    0x01, 0x03, 0x6c, 0x63, 0x64, 0x02,", one);
        Assert.Contains("static const uint16_t OWL_BUILT_SIZE[OWL_BUILT_SCREENS] = { sizeof OWL_BUILT_0 };", one);
    }

    [Fact]
    public async Task A_screen_is_built_with_its_own_values_named_and_the_others_left_to_the_server()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        ThingWithToken other = await rig.H.Enrol(rig.Me);
        Assert.True((await rig.H.Report(other.Token, new ReportedProperty("out", "temperature", "float", "read", "C", "3.5"))).Ok);
        Guid board = await ScreenTests.Dashboard(rig,
            new TileRequest("value", 0, 0, 1, 1, "Hall", rig.Thing.Id, "air", "temperature", null, null, null),
            new TileRequest("gauge", 1, 0, 1, 1, "Out", other.Thing.Id, "out", "temperature", -20, 40, null),
            new TileRequest("graph", 0, 1, 2, 1, "Day", rig.Thing.Id, "air", "temperature", null, null, 6));
        Assert.True((await rig.H.SetScreen().Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(board, "UTC"))).Ok);

        DrawnScreen drawn = await rig.H.ScreenDrawer().Draw(rig.Thing, Display.Find(Harness.Catalog, rig.Thing.Wiring, "oled1")!);

        ScreenBuild build = drawn.Build!;
        Assert.Equal(BuiltScreens.Key(build.Layout), build.Key);
        Assert.Equal(Crc32.Of(build.Settings), build.SettingsCrc);
        WireReader layout = new WireReader(build.Layout);
        Assert.Equal((1, "oled1", 2, 2, 3), (layout.U8(), layout.Str8(), layout.U8(), layout.U8(), layout.U8()));
        WireReader s = new WireReader(build.Settings);
        Assert.Equal((1, build.Key, 0, 0ul, 0, "Hall", 3), (s.U8(), s.U32(), s.I32(), s.U64(), s.I32(), s.Str8(), s.U8()));
        Assert.Equal(("Hall", 1, "air", "temperature", 0f, 0f, 0), (s.Str8(), s.U8(), s.Str8(), s.Str8(), s.F32(), s.F32(), s.U16()));
        Assert.Equal(("Out", 2, "", "", -20f, 40f, 0), (s.Str8(), s.U8(), s.Str8(), s.Str8(), s.F32(), s.F32(), s.U16()));
        Assert.Equal(("Day", 1, "air", "temperature", 0f, 0f, 6), (s.Str8(), s.U8(), s.Str8(), s.Str8(), s.F32(), s.F32(), s.U16()));
        Assert.True(s.AtEnd);
    }

    [Fact]
    public async Task A_board_built_with_its_screen_gets_settings_not_frames_until_the_screen_is_laid_out_again()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        Assert.True((await rig.H.SetWiring().Handle(rig.Me, t.Thing.Id, ScreenTests.OledWiring(), rig.H.Caller)).Ok);
        Thing thing = (await rig.H.Things.ById(t.Thing.Id))!;
        Display oled = Display.Find(Harness.Catalog, thing.Wiring, "oled1")!;
        ScreenBuild built = (await rig.H.ScreenDrawer().Draw(thing, oled)).Build!;   // the clock, as its firmware was built
        BoardClient board = rig.Board(line, screens: new[] { new BoardScreen("oled1", built.Key, built.Settings) });
        ScreenWorker worker = new ScreenWorker(rig.Gateway, rig.H.ScreenDrawer(), rig.H.Frames, Harness.Catalog, rig.H.Things, rig.H.Live, rig.H.Clock,
                                               Options.Create(new ScreensOptions()), NullLogger<ScreenWorker>.Instance);

        // It runs the wiring and draws its display itself, from the settings it was built with: nothing is sent.
        Assert.True(await board.Until(b => b.WiringsTaken == 1, GatewayRig.Wait));
        Assert.True(await GatewayRig.Until(() => rig.H.Frames.Shown(t.Thing.Id, "oled1")?.Crc == built.SettingsCrc));
        for (int i = 0; i < 3; i++)
        {
            await worker.Round();
        }

        await Task.Delay(300);
        Assert.Equal((0, 0), (board.FramesTaken, board.ScreensTaken));
        Assert.Equal(new ScreenDrawing(true, true, built.Key), rig.H.Frames.Drawing(t.Thing.Id, "oled1"));
        ScreenView view = (await rig.H.ListScreens().Handle(rig.Me)).Value!.Single();
        Assert.Equal((ScreenViews.ByController, false, ScreenViews.Shown), (view.DrawnBy, view.Rebuild, view.State));
        Assert.Equal(5, view.Twin.Split('-').Length);                                  // what its twin in the panel draws from

        // Another time zone is other settings: they come by a transfer, and it runs them.
        Assert.True((await rig.H.SetScreen().Handle(rig.Me, t.Thing.Id, "oled1", new ScreenRequest(null, "Europe/Berlin"))).Ok);
        ScreenBuild berlin = (await rig.H.ScreenDrawer().Draw((await rig.H.Things.ById(t.Thing.Id))!, oled)).Build!;
        Assert.Equal(built.Key, berlin.Key);
        Assert.NotEqual(built.SettingsCrc, berlin.SettingsCrc);
        Assert.True(await board.Until(b => b.ScreensTaken == 1, GatewayRig.Wait));
        Assert.Equal(berlin.SettingsCrc, board.SettingsOf(1)!.Value.Crc);
        Assert.True(await GatewayRig.Until(() => rig.H.Frames.Shown(t.Thing.Id, "oled1")?.Crc == berlin.SettingsCrc));
        Assert.Equal(0, board.FramesTaken);

        // Laid out again - a dashboard, not the clock its firmware holds: the server draws it, by frames.
        Guid dashboard = await ScreenTests.Dashboard(new ScreenTests.Rig(rig.H, rig.Me, thing),
            new TileRequest("text", 0, 0, 2, 1, "Hall", null, null, null, null, null, null));
        Assert.True((await rig.H.SetScreen().Handle(rig.Me, t.Thing.Id, "oled1", new ScreenRequest(dashboard, "Europe/Berlin"))).Ok);
        DrawnScreen other = await rig.H.ScreenDrawer().Draw((await rig.H.Things.ById(t.Thing.Id))!, oled);
        Assert.NotEqual(built.Key, other.Build!.Key);
        Assert.True(await board.Until(b => b.FramesTaken == 1, GatewayRig.Wait));
        Assert.Null(board.SettingsOf(1));
        Assert.Equal(other.Frame.Crc, board.FrameOf(1)!.Value.Crc);
        Assert.True(await GatewayRig.Until(() => rig.H.Frames.Shown(t.Thing.Id, "oled1")?.Crc == other.Frame.Crc &&
                                                 rig.H.Frames.Drawing(t.Thing.Id, "oled1") == new ScreenDrawing(false, true, built.Key)));
        ScreenView redrawn = (await rig.H.ListScreens().Handle(rig.Me)).Value!.Single();
        Assert.Equal((ScreenViews.ByServer, true, ScreenViews.Shown), (redrawn.DrawnBy, redrawn.Rebuild, redrawn.State));
        Assert.Equal("", redrawn.Twin);
    }

    [Fact]
    public async Task A_board_that_draws_its_screen_itself_gets_the_other_values_and_the_histories_once_it_runs_its_settings()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        Assert.True((await rig.H.SetWiring().Handle(rig.Me, t.Thing.Id, ScreenTests.OledWiring(), rig.H.Caller)).Ok);
        ThingWithToken other = await rig.H.Enrol(rig.Me, "Garden");
        Assert.True((await rig.H.Report(other.Token, new ReportedProperty("out", "temperature", "float", "read", "C", "3.5"))).Ok);
        Thing thing = (await rig.H.Things.ById(t.Thing.Id))!;
        Guid dashboard = await ScreenTests.Dashboard(new ScreenTests.Rig(rig.H, rig.Me, thing),
            new TileRequest("gauge", 0, 0, 1, 1, "Out", other.Thing.Id, "out", "temperature", -20, 40, null),
            new TileRequest("graph", 1, 0, 1, 1, "Out, 6 h", other.Thing.Id, "out", "temperature", null, null, 6));
        Assert.True((await rig.H.SetScreen().Handle(rig.Me, t.Thing.Id, "oled1", new ScreenRequest(dashboard, "UTC"))).Ok);
        Display oled = Display.Find(Harness.Catalog, thing.Wiring, "oled1")!;
        ScreenBuild built = (await rig.H.ScreenDrawer().Draw(thing, oled)).Build!;   // as its firmware was built
        BoardClient board = rig.Board(line, screens: new[] { new BoardScreen("oled1", built.Key, built.Settings) });

        // It runs its settings, as its session finds: what only the server knows is made for it then, and sent.
        Assert.True(await board.Until(b => b.WiringsTaken == 1, GatewayRig.Wait));
        Assert.True(await GatewayRig.Until(() => rig.H.Frames.Drawing(t.Thing.Id, "oled1") == new ScreenDrawing(true, true, built.Key)));
        ScreenBuild news = (await rig.H.ScreenDrawer().Draw(thing, oled)).Build!;
        Assert.True(await board.Until(b => b.ValuesTaken == 1 && b.HistoriesTaken == 1, GatewayRig.Wait));
        Assert.Equal(news.Values, board.ScreenValuesOf(1));
        Assert.Equal(news.Histories, board.ScreenHistoriesOf(1));
        Assert.Equal((0, 0), (board.FramesTaken, board.ScreensTaken));

        // The other controller's value changes: the values come again, the histories do not.
        Assert.True((await rig.H.Report(other.Token, new ReportedProperty("out", "temperature", "float", "read", "C", "4.5"))).Ok);
        ScreenBuild changed = (await rig.H.ScreenDrawer().Draw(thing, oled)).Build!;
        Assert.NotEqual(news.ValuesCrc, changed.ValuesCrc);
        Assert.Equal(news.HistoriesCrc, changed.HistoriesCrc);
        Assert.True(await board.Until(b => b.ValuesTaken == 2, GatewayRig.Wait));
        Assert.Equal(changed.Values, board.ScreenValuesOf(1));
        await Task.Delay(300);
        Assert.Equal((1, 0, 0), (board.HistoriesTaken, board.FramesTaken, board.ScreensTaken));
    }

    [Fact]
    public async Task The_build_s_header_and_one_screen_s_blob_are_mine_alone()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        (User _, string token) = await rig.H.Person("someone.else@example.com");
        Authed other = await rig.H.Authed(token);
        GetScreenBuild get = rig.H.GetScreenBuild();

        Result<byte[]> blob = await get.Blob(rig.Me, rig.Thing.Id, "oled1");
        Result<string> header = await get.Header(rig.Me, rig.Thing.Id);

        ScreenBuild build = rig.H.Frames.Drawn(rig.Thing.Id, "oled1")!.Build!;
        Assert.Equal(BuiltScreens.Blob(build), blob.Value);
        Assert.Equal(BuiltScreens.Header(new[] { build }), header.Value);
        Assert.Equal("not_found", (await get.Blob(rig.Me, rig.Thing.Id, "dht1")).Error?.Code);
        Assert.Equal("not_found", (await get.Blob(other, rig.Thing.Id, "oled1")).Error?.Code);
        Assert.Equal("not_found", (await get.Header(other, rig.Thing.Id)).Error?.Code);
    }

    [Fact]
    public async Task A_screen_s_twin_has_the_bytes_its_controller_has_and_its_own_values_as_the_server_heard_them()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        ThingWithToken garden = await rig.H.Enrol(rig.Me, "Garden");
        Assert.True((await rig.H.Report(garden.Token, new ReportedProperty("out", "temperature", "float", "read", "C", "3.5"))).Ok);
        Guid board = await ScreenTests.Dashboard(rig,
            new TileRequest("value", 0, 0, 1, 1, "Hall", rig.Thing.Id, "air", "temperature", null, null, null),
            new TileRequest("graph", 1, 0, 1, 1, "Out", garden.Thing.Id, "out", "temperature", null, null, 6));
        Assert.True((await rig.H.SetScreen().Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(board, "UTC"))).Ok);
        rig.H.Frames.Draws(rig.Thing.Id, "oled1", new ScreenDrawing(true, true));        // its controller draws the screen itself
        (User _, string token) = await rig.H.Person("someone.else@example.com");
        Authed stranger = await rig.H.Authed(token);
        GetScreenTwin get = rig.H.GetScreenTwin();

        Result<ScreenTwin> twin = await get.Handle(rig.Me, rig.Thing.Id, "oled1");

        ScreenBuild build = rig.H.Frames.Drawn(rig.Thing.Id, "oled1")!.Build!;
        Assert.True(twin.Ok, twin.Error?.Code);
        ScreenTwin t = twin.Value!;
        Assert.Equal(WiringBytes.Of(rig.Thing.Wiring), t.Wiring);
        Assert.Equal(BuiltScreens.Blob(build), t.Screen);
        Assert.Equal(build.Values, t.Values);
        Assert.Equal(build.Histories, t.Histories);
        Assert.Equal(1, Skip(new WireReader(t.Values), 5).U8());                          // the garden's value
        Assert.Equal(2, Skip(new WireReader(t.Histories), 5).U8());                       // the day under the hall's value, the garden's graph
        Assert.Contains(t.Properties, p => p.Driver == "air" && p.Name == "temperature" && p.Value == "21.5");
        Assert.Equal(rig.H.Clock.UtcNow, t.Now);
        Assert.Equal("not_found", (await get.Handle(stranger, rig.Thing.Id, "oled1")).Error?.Code);
        Assert.Equal("not_found", (await get.Handle(rig.Me, rig.Thing.Id, "dht1")).Error?.Code);
    }

    [Fact]
    public async Task A_screen_s_twin_before_its_controller_draws_it_has_nothing_of_the_server_s()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();

        Result<ScreenTwin> twin = await rig.H.GetScreenTwin().Handle(rig.Me, rig.Thing.Id, "oled1");

        Assert.True(twin.Ok, twin.Error?.Code);
        Assert.Empty(twin.Value!.Values);
        Assert.Empty(twin.Value.Histories);
        Assert.NotEmpty(twin.Value.Screen);
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    /// <summary>The reader past so many bytes.</summary>
    private static WireReader Skip(WireReader r, int bytes)
    {
        for (int i = 0; i < bytes; i++)
        {
            r.U8();
        }

        return r;
    }

    private static string Root()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "catalog", "drivers.json")) && Directory.Exists(Path.Combine(d.FullName, "firmware")))
            {
                return d.FullName;
            }
        }

        throw new InvalidOperationException("The repository's folder is not above the tests.");
    }
}
