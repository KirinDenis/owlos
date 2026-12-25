using System.Buffers.Text;
using Owlos.Application;
using Owlos.Domain;
using Owlos.FakeBoard;
using Owlos.Protocol;

namespace Owlos.Tests;

/// <summary>
/// A firmware over the air (docs/PROTOCOL.md 12, README.md 6): a finished build goes only to a controller of mine that is
/// online, of its chip, given this server's signer, and running another firmware - one at a time; its controller's session
/// gets it signed (BoardFirmware.Next), and what comes of it is said when the controller comes back: with it (running) or
/// with the one it had (went back).
/// </summary>
public class FirmwareUpdateTests
{
    private const string Before = "0.1.0+000000000000";

    internal sealed record Air(Harness H, Authed Me, Thing Thing, FirmwareBuild Build);

    /// <summary>A controller that said HELLO with this server's signer, running an older firmware, and a finished build of its own.</summary>
    internal static async Task<Air> Ready()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        Harness h = rig.H;
        await Hello(h, rig.Thing.Id, "esp32", Before, h.Signer.Fingerprint);
        Result<BuildView> started = await h.StartBuild().Handle(rig.Me, rig.Thing.Id);
        Assert.True(started.Ok, started.Error?.Message);
        Assert.True(await h.Queue.RunNext(CancellationToken.None));
        FirmwareBuild b = (await h.Builds.ById(started.Value!.Id))!;
        Assert.Equal(BuildState.Done, b.State);
        return new Air(h, rig.Me, (await h.Things.ById(rig.Thing.Id))!, b);
    }

    /// <summary>The controller's HELLO as the gateway keeps it: its chip, its firmware, its signer; it is online from now.</summary>
    internal static async Task Hello(Harness h, Guid thingId, string chip, string firmware, string signer)
    {
        Thing t = (await h.Things.ById(thingId))!;
        t.Introduced(chip, firmware, "devkit", "02:0f:a4:00:00:01", ResetReason.PowerOn, signer, h.Clock.UtcNow);
        await h.Things.SaveHello(t);
    }

    private static async Task<string?> Refused(Air air, Authed? who = null, Guid? build = null) =>
        (await air.H.SendFirmware().Handle(who ?? air.Me, build ?? air.Build.Id)).Error?.Message;

    private static List<LiveEvent> Updates(LiveSubscription news)
    {
        List<LiveEvent> got = new List<LiveEvent>();
        while (news.Reader.TryRead(out LiveEvent? e))
        {
            if (e.Kind == LiveKind.Update)
            {
                got.Add(e);
            }
        }

        return got;
    }

    [Fact]
    public async Task A_finished_build_is_sent_to_a_controller_that_takes_this_servers_firmware_and_waits_for_its_session()
    {
        Air air = await Ready();
        using LiveSubscription news = air.H.Live.Subscribe(air.Me.User.Id);
        BuildList before = (await air.H.ListBuilds().Handle(air.Me, air.Thing.Id)).Value!;
        Assert.Equal((air.H.Signer.Fingerprint, true), (before.Signer, before.Air));
        Assert.Null(before.Update);

        Result<UpdateView> sent = await air.H.SendFirmware().Handle(air.Me, air.Build.Id);

        Assert.True(sent.Ok, sent.Error?.Message);
        UpdateView u = sent.Value!;
        Assert.Equal((UpdateState.Waiting, air.Build.Version, Before, air.Build.Size, 0L, ""), (u.State, u.Version, u.From, u.Size, u.Sent, u.Words));
        Assert.Equal((air.Build.Id, air.Thing.Id), (u.Build, u.Thing));
        Assert.Null(u.Started);
        LiveEvent e = Assert.Single(Updates(news));
        Assert.Equal(("waiting", u.Id.ToString(), "0", air.Thing.Id), (e.Value, e.Name, e.Driver, e.ThingId));
        Assert.Equal(u.Id, (await air.H.ListBuilds().Handle(air.Me, air.Thing.Id)).Value!.Update!.Id);
    }

    [Fact]
    public async Task It_goes_only_to_my_controller_online_of_its_chip_with_this_servers_signer_and_running_another()
    {
        Air air = await Ready();
        (User _, string token) = await air.H.Person("other@example.com");
        Authed other = await air.H.Authed(token);
        Assert.Equal(GetBuild.NoSuchBuild.Message, await Refused(air, other));

        await Hello(air.H, air.Thing.Id, "esp32", Before, "");
        Assert.Equal(SendFirmware.NoSigner.Message, await Refused(air));
        Assert.False((await air.H.ListBuilds().Handle(air.Me, air.Thing.Id)).Value!.Air);
        await Hello(air.H, air.Thing.Id, "esp32", Before, "AAAAAAAAAAAAAAAAAAAAAA");
        Assert.Equal(SendFirmware.OtherSigner.Message, await Refused(air));
        await Hello(air.H, air.Thing.Id, "esp32s3", Before, air.H.Signer.Fingerprint);
        Assert.Equal(SendFirmware.OtherChip("esp32s3", "esp32").Message, await Refused(air));
        await Hello(air.H, air.Thing.Id, "esp32", air.Build.Version, air.H.Signer.Fingerprint);
        Assert.Equal(SendFirmware.RunsIt.Message, await Refused(air));
        await Hello(air.H, air.Thing.Id, "esp32", "0.2.0", air.H.Signer.Fingerprint);
        Assert.Equal(SendFirmware.Older("0.2.0").Message, await Refused(air));

        await Hello(air.H, air.Thing.Id, "esp32", Before, air.H.Signer.Fingerprint);
        air.H.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(SendFirmware.Offline.Message, await Refused(air));
        await Hello(air.H, air.Thing.Id, "esp32", Before, air.H.Signer.Fingerprint);

        air.H.Builder.Sources = "sources 2";                   // another build of it, still waiting for the builder
        Result<BuildView> queued = await air.H.StartBuild().Handle(air.Me, air.Thing.Id);
        Assert.True(queued.Ok, queued.Error?.Message);
        Assert.Equal(SendFirmware.NotDone.Message, await Refused(air, build: queued.Value!.Id));

        air.H.Builder.Forget(air.Build.Key);
        Assert.Equal(SendFirmware.Gone.Message, await Refused(air));
        Assert.Null(await air.H.Updates.LastOf(air.Thing.Id));
    }

    [Fact]
    public async Task One_goes_at_a_time_and_one_that_waited_too_long_gives_way_to_a_new_one()
    {
        Air air = await Ready();
        UpdateView first = (await air.H.SendFirmware().Handle(air.Me, air.Build.Id)).Value!;
        Assert.Equal(SendFirmware.OnItsWay.Message, await Refused(air));

        air.H.Clock.Advance(FirmwareUpdate.Fresh);
        await Hello(air.H, air.Thing.Id, "esp32", Before, air.H.Signer.Fingerprint);
        Result<UpdateView> second = await air.H.SendFirmware().Handle(air.Me, air.Build.Id);

        Assert.True(second.Ok, second.Error?.Message);
        Assert.NotEqual(first.Id, second.Value!.Id);
        FirmwareUpdate old = air.H.Updates.ById(first.Id)!;
        Assert.Equal((UpdateState.Failed, "A newer one was sent in its place."), (old.State, old.Words));
        Assert.NotNull(old.Finished);
    }

    [Fact]
    public async Task One_its_session_is_sending_is_never_given_way_however_long_it_takes()
    {
        Air air = await Ready();
        UpdateView first = (await air.H.SendFirmware().Handle(air.Me, air.Build.Id)).Value!;
        FirmwareOut going = (await air.H.BoardFirmware().Next((await air.H.Things.ById(air.Thing.Id))!, air.H.Clock.UtcNow))!;
        going.Update.Begin(air.H.Clock.UtcNow);
        await air.H.BoardFirmware().Keep(going.Update, air.H.Clock.UtcNow);

        air.H.Clock.Advance(FirmwareUpdate.Fresh + TimeSpan.FromMinutes(5));
        await Hello(air.H, air.Thing.Id, "esp32", Before, air.H.Signer.Fingerprint);

        Assert.Equal(SendFirmware.OnItsWay.Message, await Refused(air));
        Assert.Equal(UpdateState.Sending, air.H.Updates.ById(first.Id)!.State);
    }

    [Fact]
    public async Task The_session_gets_it_signed_and_a_controller_that_comes_back_with_it_runs_it()
    {
        Air air = await Ready();
        UpdateView sent = (await air.H.SendFirmware().Handle(air.Me, air.Build.Id)).Value!;
        BoardFirmware firmware = air.H.BoardFirmware();
        DateTimeOffset now = air.H.Clock.UtcNow;

        FirmwareOut? next = await firmware.Next((await air.H.Things.ById(air.Thing.Id))!, now);

        Assert.NotNull(next);
        Assert.Equal(sent.Id, next.Update.Id);
        Assert.Equal(air.H.Signer.PublicKey, next.Key);
        Assert.Equal(air.Build.Size, next.Bytes.Length);
        Assert.Equal(air.Build.Version, BoardClient.ImageVersion(next.Bytes));
        Assert.True(BoardClient.Holds(next.Key, air.Thing.Id, next.Bytes, next.Signature));
        Assert.False(BoardClient.Holds(next.Key, Guid.NewGuid(), next.Bytes, next.Signature));   // signed for its controller alone

        // the session writes it; the controller restarts into it
        next.Update.Begin(now);
        next.Update.Progress(next.Bytes.Length);
        next.Update.Wrote();
        await firmware.Keep(next.Update, now);
        Assert.Null(await firmware.Next((await air.H.Things.ById(air.Thing.Id))!, now));   // written: nothing more goes
        Assert.Equal(UpdateState.Written, (await air.H.Updates.LastOf(air.Thing.Id))!.State);

        await Hello(air.H, air.Thing.Id, "esp32", air.Build.Version, air.H.Signer.Fingerprint);
        await firmware.Reached((await air.H.Things.ById(air.Thing.Id))!, air.H.Clock.UtcNow);

        FirmwareUpdate done = (await air.H.Updates.LastOf(air.Thing.Id))!;
        Assert.Equal((UpdateState.Running, air.Build.Size, ""), (done.State, done.Sent, done.Words));
        Assert.NotNull(done.Finished);
        Assert.Equal(SendFirmware.RunsIt.Message, await Refused(air));
    }

    [Fact]
    public async Task A_controller_that_comes_back_with_the_firmware_it_had_went_back()
    {
        Air air = await Ready();
        await air.H.SendFirmware().Handle(air.Me, air.Build.Id);
        BoardFirmware firmware = air.H.BoardFirmware();
        DateTimeOffset now = air.H.Clock.UtcNow;
        FirmwareOut next = (await firmware.Next(air.Thing, now))!;
        next.Update.Begin(now);
        next.Update.Wrote();
        await firmware.Keep(next.Update, now);

        await Hello(air.H, air.Thing.Id, "esp32", Before, air.H.Signer.Fingerprint);
        await firmware.Reached((await air.H.Things.ById(air.Thing.Id))!, now);

        FirmwareUpdate back = (await air.H.Updates.LastOf(air.Thing.Id))!;
        Assert.Equal(UpdateState.WentBack, back.State);
        Assert.Contains(Before, back.Words);
        Assert.True((await air.H.SendFirmware().Handle(air.Me, air.Build.Id)).Ok);   // and it may go again
    }

    [Fact]
    public async Task One_that_can_no_longer_go_is_not_sent_and_says_why()
    {
        Air air = await Ready();
        BoardFirmware firmware = air.H.BoardFirmware();

        UpdateView a = (await air.H.SendFirmware().Handle(air.Me, air.Build.Id)).Value!;
        Assert.Null(await firmware.Next(air.Thing, air.H.Clock.UtcNow + FirmwareUpdate.Fresh));
        Assert.Equal(UpdateState.Failed, air.H.Updates.ById(a.Id)!.State);

        air.H.Clock.Advance(TimeSpan.FromSeconds(1));         // each update a moment after the last, as they are made
        UpdateView b = (await air.H.SendFirmware().Handle(air.Me, air.Build.Id)).Value!;
        await Hello(air.H, air.Thing.Id, "esp32", air.Build.Version, air.H.Signer.Fingerprint);   // it got it some other way, over USB
        Assert.Null(await firmware.Next((await air.H.Things.ById(air.Thing.Id))!, air.H.Clock.UtcNow));
        Assert.Equal(UpdateState.Running, air.H.Updates.ById(b.Id)!.State);

        await Hello(air.H, air.Thing.Id, "esp32", Before, air.H.Signer.Fingerprint);
        air.H.Clock.Advance(TimeSpan.FromSeconds(1));
        UpdateView c = (await air.H.SendFirmware().Handle(air.Me, air.Build.Id)).Value!;
        await Hello(air.H, air.Thing.Id, "esp32", Before, "");                                    // written over USB from another server since
        Assert.Null(await firmware.Next((await air.H.Things.ById(air.Thing.Id))!, air.H.Clock.UtcNow));
        Assert.Equal(UpdateState.Refused, air.H.Updates.ById(c.Id)!.State);

        await Hello(air.H, air.Thing.Id, "esp32", Before, air.H.Signer.Fingerprint);
        air.H.Clock.Advance(TimeSpan.FromSeconds(1));
        UpdateView d = (await air.H.SendFirmware().Handle(air.Me, air.Build.Id)).Value!;
        air.H.Builder.Forget(air.Build.Key);
        Assert.Null(await firmware.Next((await air.H.Things.ById(air.Thing.Id))!, air.H.Clock.UtcNow));
        Assert.Equal((UpdateState.Failed, "Its firmware is no longer on this server: build it again."),
                     (air.H.Updates.ById(d.Id)!.State, air.H.Updates.ById(d.Id)!.Words));
    }

    [Fact]
    public async Task One_older_than_what_its_controller_came_back_with_is_never_sent()
    {
        Air air = await Ready();
        UpdateView sent = (await air.H.SendFirmware().Handle(air.Me, air.Build.Id)).Value!;
        await Hello(air.H, air.Thing.Id, "esp32", "0.2.0+0123456789ab", air.H.Signer.Fingerprint);   // a newer one went to it over USB

        Assert.Null(await air.H.BoardFirmware().Next((await air.H.Things.ById(air.Thing.Id))!, air.H.Clock.UtcNow));
        FirmwareUpdate u = air.H.Updates.ById(sent.Id)!;
        Assert.Equal((UpdateState.Refused, SendFirmware.Older("0.2.0+0123456789ab").Message), (u.State, u.Words));
    }
}

/// <summary>A firmware over the air on real UDP: the gateway's session sends it to a board in C# (tests/FakeBoard), signed.</summary>
public class GatewayFirmwareTests
{
    /// <summary>A board given this server's signer, wired with an OLED and in its session, and a finished build of its firmware.</summary>
    private static async Task<(ThingWithToken Thing, BoardClient Board, FirmwareBuild Build)> Ready(GatewayRig rig, Action<BoardClient>? setUp = null)
    {
        rig.H.Builder.Size = 40_000;
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line, start: false);
        board.Signer = Base64Url.DecodeFromChars(rig.H.Signer.Fingerprint);
        setUp?.Invoke(board);
        rig.Start(board);
        Assert.True(await board.Until(b => b.Reports >= 1, GatewayRig.Wait));
        Assert.Equal(rig.H.Signer.Fingerprint, (await rig.H.Things.ById(t.Thing.Id))!.Signer);
        Result<WiringOutcome> w = await rig.H.SetWiring().Handle(rig.Me, t.Thing.Id, ScreenTests.OledWiring(), rig.H.Caller);
        Assert.True(w.Ok, w.Error?.Message);
        Assert.True(await board.Until(b => b.WiringsTaken == 1, GatewayRig.Wait));
        Result<BuildView> started = await rig.H.StartBuild().Handle(rig.Me, t.Thing.Id);
        Assert.True(started.Ok, started.Error?.Message);
        Assert.True(await rig.H.Queue.RunNext(CancellationToken.None));
        return (t, board, (await rig.H.Builds.ById(started.Value!.Id))!);
    }

    private static Task<bool> Until(GatewayRig rig, Guid thingId, UpdateState state) =>
        GatewayRig.Until(async () => (await rig.H.Updates.LastOf(thingId))?.State == state);

    [Fact]
    public async Task A_firmware_sent_over_the_air_is_written_and_runs_once_the_board_comes_back_with_it()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, BoardClient board, FirmwareBuild b) = await Ready(rig);
        using LiveSubscription news = rig.H.Live.Subscribe(rig.Me.User.Id);

        Result<UpdateView> sent = await rig.H.SendFirmware().Handle(rig.Me, b.Id);

        Assert.True(sent.Ok, sent.Error?.Message);
        Assert.True(await board.Until(x => x.FirmwaresTaken == 1, GatewayRig.Wait));
        Assert.Equal(b.Version, BoardClient.ImageVersion(board.FirmwareBytes!));
        Assert.True(await Until(rig, t.Thing.Id, UpdateState.Running));
        FirmwareUpdate u = (await rig.H.Updates.LastOf(t.Thing.Id))!;
        Assert.Equal((b.Size, b.Size, "0.1.0-fake"), (u.Sent, u.Size, u.From));
        Assert.Equal((b.Version, 1), (board.Firmware, board.Restarts));
        Assert.Equal(b.Version, (await rig.H.Things.ById(t.Thing.Id))!.Firmware);
        List<string> states = new List<string>();
        while (news.Reader.TryRead(out LiveEvent? e))
        {
            if (e.Kind == LiveKind.Update && (states.Count == 0 || states[^1] != e.Value))
            {
                states.Add(e.Value);
            }
        }

        Assert.Equal(new[] { "waiting", "sending", "written", "running" }, states);
        Assert.Equal(SendFirmware.RunsIt.Message, (await rig.H.SendFirmware().Handle(rig.Me, b.Id)).Error?.Message);
    }

    [Fact]
    public async Task A_board_that_comes_back_with_the_firmware_it_had_went_back()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, BoardClient board, FirmwareBuild b) = await Ready(rig, x => x.GoesBack = true);

        Assert.True((await rig.H.SendFirmware().Handle(rig.Me, b.Id)).Ok);

        Assert.True(await Until(rig, t.Thing.Id, UpdateState.WentBack));
        Assert.Contains("0.1.0-fake", (await rig.H.Updates.LastOf(t.Thing.Id))!.Words);
        Assert.Equal((1, "0.1.0-fake"), (board.FirmwaresTaken, board.Firmware));
    }

    [Fact]
    public async Task A_board_whose_signature_check_fails_or_that_has_no_room_refuses_it_and_runs_what_it_ran()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, BoardClient board, FirmwareBuild b) = await Ready(rig, x => x.SignatureFails = true);

        Assert.True((await rig.H.SendFirmware().Handle(rig.Me, b.Id)).Ok);

        Assert.True(await Until(rig, t.Thing.Id, UpdateState.Refused));
        Assert.Equal("Its signature did not hold on the controller: it was not taken.", (await rig.H.Updates.LastOf(t.Thing.Id))!.Words);
        Assert.Equal((0, 0, "0.1.0-fake"), (board.FirmwaresTaken, board.Restarts, board.Firmware));

        board.SignatureFails = false;
        board.FirmwareSlot = 1_000;
        Assert.True((await rig.H.SendFirmware().Handle(rig.Me, b.Id)).Ok);
        Assert.True(await Until(rig, t.Thing.Id, UpdateState.Refused));
        Assert.StartsWith("The controller would not take it", (await rig.H.Updates.LastOf(t.Thing.Id))!.Words);
        Assert.Equal(0, board.FirmwaresTaken);
    }
}
