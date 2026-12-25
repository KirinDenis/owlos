using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.FakeBoard;
using Owlos.Protocol;
using Owlos.Render;
using Owlos.Server.Boards;

namespace Owlos.Tests;

/// <summary>
/// The displays (docs/ARCHITECTURE.md 8, docs/PROTOCOL.md 8): the frame's
/// code, the painter, what a display shows, and a picture's way to a board.
/// </summary>
public sealed class ScreenTests
{
    internal static readonly DateTimeOffset Noon = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_display_takes_no_dashboard_of_more_tiles_than_it_lays_out_and_the_one_it_shows_cannot_grow_past_them()
    {
        Rig rig = await Ready();
        static TileRequest[] Notes(int n) => Enumerable.Range(0, n)
            .Select(i => new TileRequest(TileKind.Text, i % 2, i / 2, 1, 1, "Note " + (i + 1), null, null, null, null, null, null)).ToArray();
        Guid big = await Dashboard(rig, Notes(BuiltScreens.MaxTiles + 1));

        Result<ScreenView> refused = await rig.H.SetScreen().Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(big, "UTC"));

        Assert.Equal(Errors.BadDashboard, refused.Error?.Code);
        Assert.Contains($"{BuiltScreens.MaxTiles} tiles at most: this dashboard has {BuiltScreens.MaxTiles + 1}", refused.Error!.Message);

        Guid shown = await Dashboard(rig, Notes(BuiltScreens.MaxTiles));
        Assert.True((await rig.H.SetScreen().Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(shown, "UTC"))).Ok);
        Result<DashboardView> grown = await new SaveDashboard(rig.H.A, rig.H.Dashboards, rig.H.Screens, rig.H.ThingsOptions)
            .Handle(rig.Me, shown, new DashboardRequest("Hall", 2, Notes(BuiltScreens.MaxTiles + 1)));
        Assert.Equal(Errors.BadDashboard, grown.Error?.Code);
        Assert.StartsWith("A display shows this dashboard", grown.Error!.Message);
        Assert.True((await new SaveDashboard(rig.H.A, rig.H.Dashboards, rig.H.Screens, rig.H.ThingsOptions)
            .Handle(rig.Me, big, new DashboardRequest("Hall", 2, Notes(Owlos.Domain.Dashboard.MaxTiles)))).Ok);   // one no display shows: the browser's 48
    }

    // -- the frame (ViewOwl's palette + LZ4, 0x03) ---------------------------------------------

    [Fact]
    public void A_frame_of_few_colours_packs_small_and_reads_back_the_same()
    {
        ushort[] pixels = new ushort[240 * 240];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = i / 240 < 120 ? (ushort)0x0841 : Rgb565.Of(0x33, 0x8c, 0xed);
        }

        (ushort[] palette, byte[] indices) = PaletteCut.Of(pixels);
        byte[] frame = FrameCodec.Encode(palette, indices);

        Assert.Equal(FrameCodec.PaletteLz4, frame[0]);
        Assert.Equal(2, frame[1]);
        Assert.True(frame.Length < 1000, $"{frame.Length} bytes");
        Assert.Equal(pixels, FrameCodec.Decode(frame, pixels.Length));
    }

    [Fact]
    public void A_block_that_does_not_pack_is_stored_and_still_reads_back()
    {
        ushort[] palette = Enumerable.Range(0, 255).Select(i => (ushort)(i * 257)).ToArray();
        byte[] indices = new byte[FrameCodec.BlockPixels * 2];
        new Random(7).NextBytes(indices);
        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = (byte)(indices[i] % 255);
        }

        byte[] frame = FrameCodec.Encode(palette, indices);

        // The flag, the count, the palette, the number of blocks: then the first block's field.
        int at = 2 + 255 * 2 + 2;
        int field = frame[at] | frame[at + 1] << 8;
        Assert.NotEqual(0, field & FrameCodec.Stored);
        Assert.Equal(indices.Select(i => palette[i]), FrameCodec.Decode(frame, indices.Length));
    }

    [Fact]
    public void A_frame_cut_short_or_of_another_size_is_refused()
    {
        ushort[] pixels = Enumerable.Range(0, 128 * 64).Select(i => (ushort)(i % 3 == 0 ? 0xFFFF : 0)).ToArray();
        (ushort[] palette, byte[] indices) = PaletteCut.Of(pixels);
        byte[] frame = FrameCodec.Encode(palette, indices);

        Assert.Throws<FormatException>(() => FrameCodec.Decode(frame[..^3], pixels.Length));
        Assert.Throws<FormatException>(() => FrameCodec.Decode(frame, pixels.Length + 1));
    }

    [Fact]
    public void More_than_255_colours_come_down_to_the_255_most_used_and_the_rest_to_their_nearest()
    {
        // 255 colours of ten pixels each, and 45 more of one pixel each: one of the 255 with its green a step brighter.
        List<ushort> kept = Enumerable.Range(0, 255).Select(c => Rgb565.Of((byte)(c % 20 * 12), (byte)(c / 20 * 16), 128)).ToList();
        List<ushort> pixels = new List<ushort>();
        foreach (ushort k in kept)
        {
            pixels.AddRange(Enumerable.Repeat(k, 10));
        }

        for (int c = 0; c < 45; c++)
        {
            pixels.Add((ushort)(kept[c * 5] + 32));
        }

        (ushort[] palette, byte[] indices) = PaletteCut.Of(pixels.ToArray());

        Assert.Equal(kept.OrderBy(k => k), palette.OrderBy(p => p));
        for (int i = 0; i < 2550; i++)
        {
            Assert.Equal(pixels[i], palette[indices[i]]);
        }

        for (int c = 0; c < 45; c++)
        {
            Assert.Equal(kept[c * 5], palette[indices[2550 + c]]);
        }
    }

    // -- the painter ---------------------------------------------------------------------------

    [Fact]
    public void The_painter_draws_one_picture_to_one_frame_at_the_display_s_size()
    {
        ScreenFrame a = Harness.Painter.Paint(Picture(480, 320, round: false, mono: false));
        ScreenFrame b = Harness.Painter.Paint(Picture(480, 320, round: false, mono: false));

        Assert.Equal((480, 320), (a.Width, a.Height));
        Assert.Equal(a.Crc, b.Crc);
        Assert.Equal(Crc32.Of(a.Bytes), a.Crc);
        Assert.True(a.Bytes[1] > 8, "a picture in colour has its shades");
        Assert.Equal(480 * 320, FrameCodec.Decode(a.Bytes, 480 * 320).Length);
        byte[] png = Harness.Painter.Png(a);
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, png[..4]);
    }

    [Fact]
    public void A_frame_s_png_holds_the_frame_s_pixels_exactly()
    {
        ScreenFrame f = Harness.Painter.Paint(Picture(320, 240, round: false, mono: false));
        ushort[] pixels = FrameCodec.Decode(f.Bytes, 320 * 240);

        (int Width, int Height, byte[] Rgb)? png = ScreenPng.Read(Harness.Painter.Png(f));

        Assert.NotNull(png);
        Assert.Equal((320, 240), (png.Value.Width, png.Value.Height));
        for (int i = 0; i < pixels.Length; i++)
        {
            (byte r, byte g, byte b) = Rgb565.Rgb(pixels[i]);
            Assert.Equal((r, g, b), (png.Value.Rgb[i * 3], png.Value.Rgb[i * 3 + 1], png.Value.Rgb[i * 3 + 2]));
        }
    }

    [Fact]
    public void A_one_colour_display_gets_pixels_lit_or_dark_and_nothing_between()
    {
        ScreenFrame f = Harness.Painter.Paint(Picture(128, 64, round: false, mono: true));
        ushort[] pixels = FrameCodec.Decode(f.Bytes, 128 * 64);

        Assert.True(f.Bytes[1] <= 2);
        Assert.All(pixels, p => Assert.True(p == 0 || p == 0xFFFF));
        Assert.Contains((ushort)0xFFFF, pixels);
    }

    [Fact]
    public void Nothing_is_drawn_past_a_round_glass()
    {
        ScreenFrame f = Harness.Painter.Paint(Picture(240, 240, round: true, mono: false));
        ushort[] pixels = FrameCodec.Decode(f.Bytes, 240 * 240);

        Assert.Equal(0, pixels[0]);
        Assert.Equal(0, pixels[239]);
        Assert.Equal(0, pixels[239 * 240]);
        Assert.Equal(0, pixels[^1]);
        Assert.NotEqual(0, pixels[120 * 240 + 120]);
    }

    [Fact]
    public void The_clock_keeps_its_size_and_place_whatever_its_figures()
    {
        // In a face whose 1 is narrower than its other figures, set down as they come, 11:11 is drawn narrower
        // than 20:48 and moves to stay in the middle. Every figure stands in a cell of one width, so the two
        // pictures differ in the time's rows only, and only where the figures themselves are.
        ushort[] narrow = Clock(new DateTimeOffset(2030, 1, 1, 11, 11, 0, TimeSpan.Zero));
        ushort[] wide = Clock(new DateTimeOffset(2030, 1, 1, 20, 48, 0, TimeSpan.Zero));
        (int Top, int Bottom) time = Differing(narrow, wide, 128);
        (int Top, int Bottom) none = Differing(Clock(new DateTimeOffset(2030, 1, 1, 20, 48, 10, TimeSpan.Zero)), wide, 128);

        Assert.True(time.Top > 0 && time.Bottom < 50, $"the time's rows {time.Top} to {time.Bottom}");
        Assert.True(time.Bottom - time.Top < 30, "one band of figures");
        Assert.Equal((-1, -1), none);
    }

    private static ushort[] Clock(DateTimeOffset now)
    {
        PictureTile[] tiles = { new(TileKind.Clock, 0, 0, 1, 1, "") };
        ScreenFrame f = Harness.Painter.Paint(new ScreenPicture(128, 64, false, true, 1, 1, tiles, now, TimeZoneInfo.Utc));
        return FrameCodec.Decode(f.Bytes, 128 * 64);
    }

    /// <summary>The first and the last row where two pictures differ; (-1, -1) when they are the same.</summary>
    private static (int Top, int Bottom) Differing(ushort[] a, ushort[] b, int width)
    {
        int top = -1;
        int bottom = -1;
        for (int row = 0; row < a.Length / width; row++)
        {
            if (!a.AsSpan(row * width, width).SequenceEqual(b.AsSpan(row * width, width)))
            {
                top = top < 0 ? row : top;
                bottom = row;
            }
        }

        return (top, bottom);
    }

    /// <summary>A screen of one of each: a value with its day, a gauge, a switch, a graph.</summary>
    private static ScreenPicture Picture(int width, int height, bool round, bool mono)
    {
        List<SeriesPoint> day = new List<SeriesPoint>();
        for (int i = 0; i < 96; i++)
        {
            double v = 21 + Math.Sin(i / 15.0);
            day.Add(new SeriesPoint(Noon.AddHours(-24).AddMinutes(i * 15 + 7.5), v, v - 0.1, v + 0.1, 3));
        }

        PictureTile[] tiles =
        {
            new(TileKind.Value, 0, 0, 1, 1, "Hall") { Value = "21.5", Unit = "°C", UnitCode = "C", Series = day, From = Noon.AddHours(-24), To = Noon, Foot = "Day 20.0 to 22.0 °C" },
            new(TileKind.Gauge, 1, 0, 1, 1, "Humidity") { Value = "46", Unit = "%", UnitCode = "%", Number = 46, Min = 0, Max = 100 },
            new(TileKind.Switch, 0, 1, 1, 1, "Lamp") { Value = "On", On = true, Bool = true },
            new(TileKind.Graph, 1, 1, 1, 1, "Hall, the day") { Unit = "°C", UnitCode = "C", Series = day, From = Noon.AddHours(-24), To = Noon, Span = "1 day" },
        };
        return new ScreenPicture(width, height, round, mono, 2, 2, tiles, Noon, TimeZoneInfo.Utc);
    }

    // -- the words and the marks ---------------------------------------------------------------

    [Fact]
    public void Values_are_written_as_the_panel_writes_them()
    {
        Assert.Equal("21.5", ValueWords.Number("21.456", "C"));
        Assert.Equal("°C", ValueWords.Unit("C"));
        Assert.Equal("1,013", ValueWords.Number("1013.4", "hPa"));
        Assert.Equal("612 ppm", ValueWords.Number("612.4", "ppm") + " " + ValueWords.Unit("ppm"));    // a CCS811 counts whole
        Assert.Equal("0.10", ValueWords.Number("0.1", "V"));
        Assert.Equal(new[] { "Motion", "No motion" }, ValueWords.BoolWords("motion"));
        Assert.Equal(new[] { "Yes", "No" }, ValueWords.BoolWords("rain"));
        Assert.Equal("5 min ago", ValueWords.Ago(Noon.AddMinutes(-5), Noon));
    }

    [Fact]
    public void A_time_zone_is_a_name_of_a_known_shape_and_an_unknown_one_is_utc()
    {
        Assert.Same(TimeZoneInfo.Utc, ScreenZones.Of("UTC"));
        Assert.True(ScreenZones.LooksRight("Europe/Bratislava"));
        Assert.True(ScreenZones.LooksRight("Etc/GMT+1"));
        Assert.True(ScreenZones.LooksRight("Pacific Standard Time (Mexico)"));
        Assert.False(ScreenZones.LooksRight("../../etc/passwd"));
        Assert.False(ScreenZones.LooksRight("/etc/localtime"));
        Assert.False(ScreenZones.LooksRight(" UTC"));
        Assert.False(ScreenZones.LooksRight(""));
        IReadOnlyList<ZoneView> all = ScreenZones.All(Noon);
        Assert.Equal("UTC", all[0].Id);
        Assert.True(all.Count > 20, $"{all.Count} zones");
        Assert.All(all, z => Assert.NotNull(ScreenZones.Find(z.Id)));
        Assert.Equal(all.Count, all.Select(z => z.Id).Distinct().Count());
        Assert.Null(ScreenZones.Find("Nowhere/No_Such_Place"));
        Assert.Same(TimeZoneInfo.Utc, ScreenZones.Of("Nowhere/No_Such_Place"));
    }

    // -- what a display shows ------------------------------------------------------------------

    internal sealed record Rig(Harness H, Authed Me, Thing Thing);

    /// <summary>A person, a controller that reported its air and its lamp, wired with an OLED of the given height.</summary>
    internal static async Task<Rig> Ready(int height = 64)
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken t = await h.Enrol(me);
        Assert.True((await h.Report(t.Token,
            new ReportedProperty("air", "temperature", "float", "read", "C", "21.5"),
            new ReportedProperty("lamp", "on", "bool", "write", "", "true"))).Ok);
        Result<WiringOutcome> w = await h.SetWiring().Handle(me, t.Thing.Id, OledWiring(height), h.Caller);
        Assert.True(w.Ok, w.Error?.Message);
        return new Rig(h, me, (await h.Things.ById(t.Thing.Id))!);
    }

    internal static WiringRequest OledWiring(int height = 64) => new("esp32", new[]
    {
        new DeviceRequest("dht1", "dht", "Hall air", "own", new Dictionary<string, int> { ["data"] = 4 }, null),
        new DeviceRequest("oled1", "ssd1306", "Hall screen", "own", new Dictionary<string, int> { ["sda"] = 21, ["scl"] = 22 },
                          new Dictionary<string, int> { ["height"] = height }),
    });

    internal static async Task<Guid> Dashboard(Rig rig, params TileRequest[] tiles)
    {
        Result<DashboardView> made = await new AddDashboard(rig.H.A, rig.H.Dashboards).Handle(rig.Me, new NewDashboardRequest("Hall"));
        Result<DashboardView> saved = await new SaveDashboard(rig.H.A, rig.H.Dashboards, rig.H.Screens, rig.H.ThingsOptions)
            .Handle(rig.Me, made.Value!.Id, new DashboardRequest("Hall", 2, tiles));
        Assert.True(saved.Ok, saved.Error?.Message);
        return made.Value!.Id;
    }

    [Fact]
    public async Task A_display_with_nothing_chosen_shows_the_clock_at_its_own_size()
    {
        Rig rig = await Ready(height: 32);
        Display oled = Display.Find(Harness.Catalog, rig.Thing.Wiring, "oled1")!;

        DrawnScreen drawn = await rig.H.ScreenDrawer().Draw(rig.Thing, oled);

        Assert.Equal((byte)1, oled.Number);                           // its place in the wiring: dht1 is 0
        Assert.True(oled.Mono);
        Assert.Equal((128, 32), (drawn.Frame.Width, drawn.Frame.Height));
        Assert.Null(drawn.DashboardId);
        Assert.True(drawn.Clocked);
        Assert.Same(drawn, rig.H.Frames.Drawn(rig.Thing.Id, "oled1"));
    }

    [Fact]
    public async Task A_display_on_a_dashboard_is_drawn_from_its_tiles_and_knows_whose_news_draws_it_again()
    {
        Rig rig = await Ready();
        Guid board = await Dashboard(rig, new TileRequest("value", 0, 0, 1, 1, null, rig.Thing.Id, "air", "temperature", null, null, null));
        using LiveSubscription news = rig.H.Live.Subscribe(rig.Me.User.Id);

        Result<ScreenView> set = await rig.H.SetScreen().Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(board, "UTC"));
        DrawnScreen drawn = await rig.H.ScreenDrawer().Draw(rig.Thing, Display.Find(Harness.Catalog, rig.Thing.Wiring, "oled1")!);

        Assert.True(set.Ok, set.Error?.Message);
        Assert.Equal(board, set.Value!.DashboardId);
        Assert.Equal(board, drawn.DashboardId);
        Assert.Contains(ScreenFrames.ValueKey(rig.Thing.Id, "air", "temperature"), drawn.Shows);
        Assert.Contains(ScreenFrames.ThingKey(rig.Thing.Id), drawn.Shows);
        Assert.False(drawn.Clocked);
        Assert.True(news.Reader.TryRead(out LiveEvent? e));
        Assert.Equal((LiveKind.Screen, "oled1", LiveScreen.Set), (e!.Kind, e.Driver, e.Name));
    }

    [Fact]
    public async Task Only_a_display_of_the_wiring_and_a_dashboard_of_mine_can_be_chosen()
    {
        Rig rig = await Ready();
        (User _, string token) = await rig.H.Person("someone.else@example.com");
        Authed other = await rig.H.Authed(token);
        Result<DashboardView> theirs = await new AddDashboard(rig.H.A, rig.H.Dashboards).Handle(other, new NewDashboardRequest("Theirs"));
        SetScreen set = rig.H.SetScreen();

        Assert.Equal("not_found", (await set.Handle(rig.Me, rig.Thing.Id, "dht1", new ScreenRequest(null, "UTC"))).Error?.Code);
        Assert.Equal("not_found", (await set.Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(theirs.Value!.Id, "UTC"))).Error?.Code);
        Assert.Equal("not_found", (await set.Handle(other, rig.Thing.Id, "oled1", new ScreenRequest(null, "UTC"))).Error?.Code);
        Assert.Equal("bad_request", (await set.Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(null, "Nowhere/No_Such_Place"))).Error?.Code);
        Assert.Equal("bad_request", (await set.Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(null, "../../etc/passwd"))).Error?.Code);
        ZoneView some = ScreenZones.All(Noon).First(z => z.Id != "UTC");
        Result<ScreenView> kept = await set.Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(null, some.Id));
        Assert.True(kept.Ok, kept.Error?.Message);
        Assert.Equal(some.Id, kept.Value!.TimeZone);
        Assert.True(kept.Value.TimeZoneKnown);
        Assert.Equal(some.Id, (await set.Handle(rig.Me, rig.Thing.Id, "oled1", new ScreenRequest(null, null))).Value!.TimeZone);   // not named: kept
    }

    [Fact]
    public async Task The_displays_are_listed_with_their_size_and_how_they_stand()
    {
        Rig rig = await Ready();

        Result<IReadOnlyList<ScreenView>> list = await rig.H.ListScreens().Handle(rig.Me);

        ScreenView v = Assert.Single(list.Value!);
        Assert.Equal(("oled1", 128, 64, true, false), (v.Device, v.Width, v.Height, v.Mono, v.Round));
        Assert.Equal(ScreenViews.Wiring, v.State);                     // the board has not taken the wiring with it yet
        Assert.Equal("", v.Picture);
    }

    [Fact]
    public async Task The_picture_of_a_display_is_a_png_drawn_once_while_it_is_fresh()
    {
        Rig rig = await Ready();
        GetScreenPicture get = rig.H.GetScreenPicture();

        Result<byte[]> first = await get.Handle(rig.Me, rig.Thing.Id, "oled1");
        DrawnScreen drawn = rig.H.Frames.Drawn(rig.Thing.Id, "oled1")!;
        Result<byte[]> second = await get.Handle(rig.Me, rig.Thing.Id, "oled1");

        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, first.Value![..4]);
        Assert.Equal(first.Value, second.Value);
        Assert.Same(drawn, rig.H.Frames.Drawn(rig.Thing.Id, "oled1"));
        Assert.Equal("not_found", (await get.Handle(rig.Me, rig.Thing.Id, "dht1")).Error?.Code);
    }

    // -- a picture's way to a board ------------------------------------------------------------

    [Fact]
    public async Task A_board_s_display_gets_its_picture_once_and_again_only_when_it_changes()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line);
        Assert.True(await board.Until(b => b.Reports >= 1, GatewayRig.Wait));
        Result<WiringOutcome> w = await rig.H.SetWiring().Handle(rig.Me, t.Thing.Id, OledWiring(), rig.H.Caller);
        Assert.True(w.Ok, w.Error?.Message);
        Assert.True(await board.Until(b => b.WiringsTaken == 1, GatewayRig.Wait));
        Assert.True(await GatewayRig.Until(async () => (await rig.H.Things.ById(t.Thing.Id)) is { } k && k.BoardWiringCrc == k.WiringCrc));
        ScreenWorker worker = new ScreenWorker(rig.Gateway, rig.H.ScreenDrawer(), rig.H.Frames, Harness.Catalog, rig.H.Things, rig.H.Live, rig.H.Clock,
                                               Options.Create(new ScreensOptions()), NullLogger<ScreenWorker>.Instance);

        Assert.True(await GatewayRig.Until(async () =>
        {
            await worker.Round();
            return board.FramesTaken == 1;
        }));
        DrawnScreen drawn = rig.H.Frames.Drawn(t.Thing.Id, "oled1")!;
        (uint crc, byte[] bytes) = board.FrameOf(1)!.Value;
        Assert.Equal(drawn.Frame.Crc, crc);
        Assert.Equal(128 * 64, FrameCodec.Decode(bytes, 128 * 64).Length);
        Assert.True(await GatewayRig.Until(() => rig.H.Frames.Shown(t.Thing.Id, "oled1")?.Crc == crc));

        // The same picture again is no news; the clock's next minute is.
        for (int i = 0; i < 3; i++)
        {
            await worker.Round();
        }

        await Task.Delay(300);
        Assert.Equal(1, board.FramesTaken);
        rig.H.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(await GatewayRig.Until(async () =>
        {
            await worker.Round();
            return board.FramesTaken == 2;
        }));
        Assert.NotEqual(crc, board.FrameOf(1)!.Value.Crc);
    }

    [Fact]
    public async Task A_board_s_picture_says_online_for_as_long_as_its_session_hears_it()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line);
        Assert.True(await board.Until(b => b.Reports >= 1, GatewayRig.Wait));
        Result<WiringOutcome> w = await rig.H.SetWiring().Handle(rig.Me, t.Thing.Id, OledWiring(), rig.H.Caller);
        Assert.True(w.Ok, w.Error?.Message);
        Assert.True(await GatewayRig.Until(async () => (await rig.H.Things.ById(t.Thing.Id)) is { } k && k.BoardWiringCrc == k.WiringCrc));
        ScreenWorker worker = new ScreenWorker(rig.Gateway, rig.H.ScreenDrawer(), rig.H.Frames, Harness.Catalog, rig.H.Things, rig.H.Live, rig.H.Clock,
                                               Options.Create(new ScreensOptions()), NullLogger<ScreenWorker>.Instance);
        Assert.True(await GatewayRig.Until(async () =>
        {
            await worker.Round();
            return board.FramesTaken == 1;
        }));

        // Forty seconds on it says something; forty more, and the clock's next minute draws it again: more than a minute
        // after it came, less than one after it was last heard.
        rig.H.Clock.Advance(TimeSpan.FromSeconds(40));
        DateTimeOffset said = rig.H.Clock.UtcNow;
        board.Set("dht1", "temperature", WireValue.OfFloat(23.5f));
        Assert.True(await GatewayRig.Until(() => rig.Gateway.Table.ByThing(t.Thing.Id)?.LastHeard >= said));
        rig.H.Clock.Advance(TimeSpan.FromSeconds(40));
        Assert.True(await GatewayRig.Until(async () =>
        {
            await worker.Round();
            return board.FramesTaken == 2;
        }));
        uint taken = board.FrameOf(1)!.Value.Crc;

        // The same picture drawn for it online, and offline: the board has the online one.
        DateTimeOffset now = rig.H.Clock.UtcNow;
        Thing online = (await rig.H.Things.ById(t.Thing.Id))!;
        online.Heard(now);
        Thing offline = (await rig.H.Things.ById(t.Thing.Id))!;
        offline.Left(now);
        Display oled = Display.Of(Harness.Catalog, online.Wiring).Single(d => d.Device.Id == "oled1");
        uint onlineCrc = (await rig.H.ScreenDrawer().Draw(online, oled)).Frame.Crc;
        uint offlineCrc = (await rig.H.ScreenDrawer().Draw(offline, oled)).Frame.Crc;
        Assert.NotEqual(onlineCrc, offlineCrc);
        Assert.Equal(onlineCrc, taken);
    }
}
