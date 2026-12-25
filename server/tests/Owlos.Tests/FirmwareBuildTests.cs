using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Tests;

/// <summary>
/// The firmware the server builds (docs/ARCHITECTURE.md 11.4, 11.5): a build waits for the one builder,
/// the same inputs are built once, a person has one build on its way and so many a day, and nobody sees
/// another person's builds. The builder is FakeFirmwareBuilder; FirmwareBuilderTests run the real one.
/// </summary>
public class FirmwareBuildTests
{
    private static async Task<(Authed Me, Thing Thing)> Another(Harness h, string email)
    {
        (User _, string token) = await h.Person(email);
        Authed me = await h.Authed(token);
        ThingWithToken t = await h.Enrol(me, "Shelf");
        Result<WiringOutcome> w = await h.SetWiring().Handle(me, t.Thing.Id, ScreenTests.OledWiring(), h.Caller);
        Assert.True(w.Ok, w.Error?.Message);
        return (me, (await h.Things.ById(t.Thing.Id))!);
    }

    private static List<string> States(LiveSubscription news)
    {
        List<string> states = new List<string>();
        while (news.Reader.TryRead(out LiveEvent? e))
        {
            if (e.Kind == LiveKind.Build)
            {
                states.Add(e.Value);
            }
        }

        return states;
    }

    [Fact]
    public async Task A_build_waits_for_the_builder_then_is_built_and_named_by_its_key()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        using LiveSubscription news = rig.H.Live.Subscribe(rig.Me.User.Id);

        Result<BuildView> started = await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id);

        Assert.True(started.Ok, started.Error?.Message);
        BuildView b = started.Value!;
        FirmwareBuild record = (await rig.H.Builds.ById(b.Id))!;
        Assert.Equal((BuildState.Queued, "esp32", 0, false), (b.State, b.Chip, b.Ahead, b.Cached));
        Assert.Equal("0.1.0+" + record.Key[..FirmwareBuild.IdLength], b.Version);
        Assert.Equal((rig.Me.User.Id, rig.Thing.Id), (record.OwnerId, record.ThingId));
        Assert.Equal(0, rig.H.Builder.Builds);
        // what it builds in is the controller's own header, the one GET .../screens/build.h gives
        Assert.Equal((await rig.H.GetScreenBuild().Header(rig.Me, rig.Thing.Id)).Value, rig.H.Builder.Screens.Single());

        Assert.True(await rig.H.Queue.RunNext(CancellationToken.None));
        Assert.False(await rig.H.Queue.RunNext(CancellationToken.None));

        BuildView done = (await rig.H.GetBuild().Handle(rig.Me, b.Id)).Value!;
        Assert.Equal((BuildState.Done, 1_027_712L, false, ""), (done.State, done.Size, done.Cached, done.Error));
        Assert.NotNull(done.Started);
        Assert.NotNull(done.Finished);
        Assert.Equal(1, rig.H.Builder.Builds);
        Assert.Equal(new[] { "queued", "running", "done" }, States(news));
        BuildList list = (await rig.H.ListBuilds().Handle(rig.Me, rig.Thing.Id)).Value!;
        Assert.True(list.Can);
        Assert.Equal(b.Id, list.Builds.Single().Id);
        Assert.Equal($"/kept/{record.Key}/manifest.json", (await rig.H.GetBuild().File(rig.Me, b.Id, "manifest.json")).Value);
        Assert.Equal($"/kept/{record.Key}/owlos.bin", (await rig.H.GetBuild().File(rig.Me, b.Id, "owlos.bin")).Value);
    }

    [Fact]
    public async Task The_same_inputs_are_built_once_and_cost_nothing_the_second_time()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        rig.H.Firmware.PerDay = 1;
        BuildView first = (await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id)).Value!;
        await rig.H.Queue.RunNext(CancellationToken.None);
        rig.H.Clock.Advance(TimeSpan.FromMinutes(1));

        Result<BuildView> again = await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id);

        Assert.True(again.Ok, again.Error?.Message);
        Assert.NotEqual(first.Id, again.Value!.Id);
        Assert.Equal((BuildState.Done, true, first.Version, 1_027_712L), (again.Value.State, again.Value.Cached, again.Value.Version, again.Value.Size));
        Assert.Equal(1, rig.H.Builder.Builds);
        Assert.Contains("Built before with the same inputs", rig.H.Builder.LogOf(again.Value.Id));
        Assert.Equal(1, await rig.H.Builds.CountSince(rig.Me.User.Id, ScreenTests.Noon.AddYears(-100)));
    }

    [Fact]
    public async Task A_build_made_while_it_waited_is_taken_and_nothing_is_compiled()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        BuildView b = (await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id)).Value!;
        rig.H.Builder.Keep((await rig.H.Builds.ById(b.Id))!.Key, 555);

        Assert.True(await rig.H.Queue.RunNext(CancellationToken.None));

        FirmwareBuild done = (await rig.H.Builds.ById(b.Id))!;
        Assert.Equal((BuildState.Done, true, 555L), (done.State, done.Cached, done.Size));
        Assert.Equal(0, rig.H.Builder.Builds);
    }

    [Fact]
    public async Task A_build_is_built_from_the_sources_as_they_are_when_its_turn_comes_and_named_by_them()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        BuildView asked = (await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id)).Value!;
        string before = (await rig.H.Builds.ById(asked.Id))!.Key;
        rig.H.Builder.Sources = "sources 2";                                       // the server's sources change while it waits

        Assert.True(await rig.H.Queue.RunNext(CancellationToken.None));

        FirmwareBuild built = (await rig.H.Builds.ById(asked.Id))!;
        Assert.NotEqual(before, built.Key);
        Assert.Equal("0.1.0+" + built.Key[..FirmwareBuild.IdLength], built.Version);
        Assert.Equal((BuildState.Done, false), (built.State, built.Cached));
        Assert.NotNull(rig.H.Builder.Kept(built.Key));                             // the firmware is kept under the key of what it was built from
        Assert.Null(rig.H.Builder.Kept(before));
        Assert.Contains("The sources changed while this build waited", rig.H.Builder.LogOf(asked.Id));
        Assert.Equal(built.Version, (await rig.H.GetBuild().Handle(rig.Me, asked.Id)).Value!.Version);
    }

    [Fact]
    public async Task Deleting_the_account_takes_its_dashboards_and_the_firmware_built_and_sent_for_it_which_its_export_holds()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        Guid dashboard = await ScreenTests.Dashboard(rig);
        BuildView asked = (await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id)).Value!;
        Assert.True(await rig.H.Queue.RunNext(CancellationToken.None));
        FirmwareBuild built = (await rig.H.Builds.ById(asked.Id))!;
        FirmwareUpdate sent = FirmwareUpdate.Ask(Guid.NewGuid(), rig.Me.User.Id, rig.Thing.Id, built.Id, built.Version, "0.1.0", built.Size, rig.H.Clock.UtcNow);
        await rig.H.Updates.Add(sent);
        // another person built the same key: that firmware stays for them
        (Authed other, Thing shelf) = await Another(rig.H, "other@example.com");
        FirmwareBuild theirs = FirmwareBuild.Queue(Guid.NewGuid(), other.User.Id, shelf.Id, "esp32", built.Key, built.Version, built.Commit, false, rig.H.Clock.UtcNow);
        await rig.H.Builds.Add(theirs);

        ExportView export = (await rig.H.ExportData().Handle(rig.Me, rig.H.Caller)).Value!;
        Assert.Equal(dashboard, Assert.Single(export.Dashboards).Id);
        Assert.Equal(built.Id, Assert.Single(export.Builds).Id);
        Assert.Equal(sent.Id, Assert.Single(export.Updates).Id);

        Assert.True((await rig.H.DeleteAccount().Handle(rig.Me, new DeleteAccountRequest(Harness.Password), rig.H.Caller)).Ok);

        Assert.Empty(await rig.H.Dashboards.ListOf(rig.Me.User.Id));
        Assert.Empty(await rig.H.Builds.OfOwner(rig.Me.User.Id));
        Assert.Empty(await rig.H.Updates.OfOwner(rig.Me.User.Id));
        Assert.NotNull(await rig.H.Builds.ById(theirs.Id));
        (IReadOnlyCollection<Guid> Builds, IReadOnlyCollection<string> Keys) wiped = rig.H.Builder.Wiped!.Value;
        Assert.Equal(new[] { built.Id }, wiped.Builds);                           // its log
        Assert.Empty(wiped.Keys);                                                  // the key another build has stays
        Assert.Equal("", rig.H.Builder.LogOf(built.Id));
    }

    [Fact]
    public async Task Deleting_the_account_takes_the_firmware_and_screens_of_a_key_no_other_build_has()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        BuildView asked = (await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id)).Value!;
        Assert.True(await rig.H.Queue.RunNext(CancellationToken.None));
        FirmwareBuild built = (await rig.H.Builds.ById(asked.Id))!;
        Assert.NotNull(rig.H.Builder.Kept(built.Key));

        Assert.True((await rig.H.DeleteAccount().Handle(rig.Me, new DeleteAccountRequest(Harness.Password), rig.H.Caller)).Ok);

        Assert.Equal(new[] { built.Key }, rig.H.Builder.Wiped!.Value.Keys);
        Assert.Null(rig.H.Builder.Kept(built.Key));
    }

    [Fact]
    public async Task A_build_whose_account_was_deleted_while_it_was_built_is_let_finish_and_writes_no_row_again()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        rig.H.Builder.Hold = true;
        BuildView asked = (await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id)).Value!;
        Task<bool> running = rig.H.Queue.RunNext(CancellationToken.None);
        for (int i = 0; i < 200 && (await rig.H.Builds.ById(asked.Id))?.State != BuildState.Running; i++)
        {
            await Task.Delay(10);
        }

        Assert.True((await rig.H.DeleteAccount().Handle(rig.Me, new DeleteAccountRequest(Harness.Password), rig.H.Caller)).Ok);
        rig.H.Builder.Release();

        Assert.True(await running);                                                // no throw: its row is gone, and stays gone
        Assert.Null(await rig.H.Builds.ById(asked.Id));
    }

    [Fact]
    public async Task A_person_has_one_build_on_its_way_and_so_many_a_day()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        rig.H.Firmware.PerDay = 2;
        StartBuild start = rig.H.StartBuild();
        Assert.True((await start.Handle(rig.Me, rig.Thing.Id)).Ok);

        Result<BuildView> second = await start.Handle(rig.Me, rig.Thing.Id);
        Assert.Equal((Errors.Conflict, StartBuild.OnItsWay.Message), (second.Error?.Code, second.Error?.Message));

        await rig.H.Queue.RunNext(CancellationToken.None);
        rig.H.Builder.Sources = "sources 2";
        Assert.True((await start.Handle(rig.Me, rig.Thing.Id)).Ok);
        await rig.H.Queue.RunNext(CancellationToken.None);
        rig.H.Builder.Sources = "sources 3";
        Result<BuildView> third = await start.Handle(rig.Me, rig.Thing.Id);
        Assert.Equal(Errors.RateLimited, third.Error?.Code);
        Assert.NotNull(third.Error!.RetryAfter);

        // inputs built before cost nothing, at the limit too
        rig.H.Builder.Sources = "sources 1";
        Result<BuildView> kept = await start.Handle(rig.Me, rig.Thing.Id);
        Assert.True(kept.Ok, kept.Error?.Message);
        Assert.True(kept.Value!.Cached);

        rig.H.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        rig.H.Builder.Sources = "sources 3";
        Assert.True((await start.Handle(rig.Me, rig.Thing.Id)).Ok);
        Assert.Equal(2, rig.H.Builder.Builds);
    }

    [Fact]
    public async Task The_queue_has_room_for_so_many_and_says_who_goes_first()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        (Authed second, Thing shelf) = await Another(rig.H, "second@example.com");
        (Authed third, Thing hall) = await Another(rig.H, "third@example.com");
        rig.H.Firmware.Queue = 2;
        rig.H.Builder.Hold = true;
        BuildView a = (await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id)).Value!;
        rig.H.Builder.Sources = "sources 2";
        BuildView b = (await rig.H.StartBuild().Handle(second, shelf.Id)).Value!;

        Result<BuildView> c = await rig.H.StartBuild().Handle(third, hall.Id);

        Assert.Equal((0, 1), (a.Ahead, b.Ahead));
        Assert.Equal((Errors.RateLimited, StartBuild.Busy.Message), (c.Error?.Code, c.Error?.Message));
        Task<bool> running = rig.H.Queue.RunNext(CancellationToken.None);
        for (int i = 0; i < 200 && (await rig.H.Builds.ById(a.Id))!.State != BuildState.Running; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(BuildState.Running, (await rig.H.GetBuild().Handle(rig.Me, a.Id)).Value!.State);
        Assert.Equal(1, (await rig.H.GetBuild().Handle(second, b.Id)).Value!.Ahead);   // the one being built goes first
        rig.H.Builder.Release();
        Assert.True(await running);
        Assert.Equal(0, (await rig.H.GetBuild().Handle(second, b.Id)).Value!.Ahead);
    }

    [Fact]
    public async Task Someone_else_s_builds_and_controllers_are_not_found()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        (User _, string token) = await rig.H.Person("someone.else@example.com");
        Authed other = await rig.H.Authed(token);
        BuildView b = (await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id)).Value!;
        await rig.H.Queue.RunNext(CancellationToken.None);
        GetBuild get = rig.H.GetBuild();

        Assert.Equal(Errors.NotFound, (await get.Handle(other, b.Id)).Error?.Code);
        Assert.Equal(Errors.NotFound, (await get.File(other, b.Id, "manifest.json")).Error?.Code);
        Assert.Equal(Errors.NotFound, (await get.Log(other, b.Id, 0, 1000)).Error?.Code);
        Assert.Equal(Errors.NotFound, (await rig.H.StartBuild().Handle(other, rig.Thing.Id)).Error?.Code);
        Assert.Equal(Errors.NotFound, (await rig.H.ListBuilds().Handle(other, rig.Thing.Id)).Error?.Code);
        Assert.Equal(Errors.NotFound, (await get.Handle(rig.Me, Guid.NewGuid())).Error?.Code);
    }

    [Fact]
    public async Task A_build_gives_its_files_by_their_names_alone_and_only_once_it_is_done()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        BuildView b = (await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id)).Value!;
        GetBuild get = rig.H.GetBuild();

        Assert.Equal(GetBuild.NotBuilt.Message, (await get.File(rig.Me, b.Id, "manifest.json")).Error?.Message);
        await rig.H.Queue.RunNext(CancellationToken.None);
        foreach (string bad in new[] { "../manifest.json", "..\\owlos.bin", "built_screens.h", "manifest.json/", "", "owlos.elf", "a/owlos.bin" })
        {
            Assert.Equal(GetBuild.NoSuchFile.Message, (await get.File(rig.Me, b.Id, bad)).Error?.Message);
        }

        Assert.True((await get.File(rig.Me, b.Id, "partition-table.bin")).Ok);
        Assert.True((await get.File(rig.Me, b.Id, "ota_data_initial.bin")).Ok);
    }

    [Fact]
    public async Task A_server_that_does_not_build_says_why()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        rig.H.Builder.Why = "This server builds no firmware: its settings name no firmware sources (Firmware:Sources).";

        Result<BuildView> started = await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id);
        BuildList list = (await rig.H.ListBuilds().Handle(rig.Me, rig.Thing.Id)).Value!;

        Assert.Equal((Errors.NoBuilds, rig.H.Builder.Why), (started.Error?.Code, started.Error?.Message));
        Assert.Equal((false, rig.H.Builder.Why), (list.Can, list.Why));
        Assert.Empty(list.Builds);
    }

    [Fact]
    public async Task A_controller_with_no_chip_or_no_screen_is_not_built()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken bare = await h.Enrol(me, "Bare");
        ThingWithToken air = await h.Enrol(me, "Air");
        WiringRequest dhtOnly = new("esp32", new[]
        {
            new DeviceRequest("dht1", "dht", "Hall air", "own", new Dictionary<string, int> { ["data"] = 4 }, null),
        });
        Assert.True((await h.SetWiring().Handle(me, air.Thing.Id, dhtOnly, h.Caller)).Ok);

        Assert.Equal(StartBuild.NoChip.Message, (await h.StartBuild().Handle(me, bare.Thing.Id)).Error?.Message);
        Assert.Equal(StartBuild.NoScreens.Message, (await h.StartBuild().Handle(me, air.Thing.Id)).Error?.Message);
        Assert.Empty(h.Builder.Screens);
    }

    [Fact]
    public async Task A_failed_build_says_why_and_its_log_keeps_what_it_said()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        rig.H.Builder.Error = "ESP-IDF did not build it: the end of its log says why.";
        BuildView b = (await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id)).Value!;

        await rig.H.Queue.RunNext(CancellationToken.None);

        BuildView failed = (await rig.H.GetBuild().Handle(rig.Me, b.Id)).Value!;
        Assert.Equal((BuildState.Failed, rig.H.Builder.Error), (failed.State, failed.Error));
        (FirmwareBuild _, BuildLogPart part) = (await rig.H.GetBuild().Log(rig.Me, b.Id, 0, 65536)).Value;
        Assert.Contains("waiting for the server's builder", part.Text);
        Assert.Contains("[1/2] Building C object main.c.obj", part.Text);
        Assert.EndsWith(rig.H.Builder.Error + "\n", part.Text);
        Assert.Equal(Errors.NotFound, (await rig.H.GetBuild().File(rig.Me, b.Id, "manifest.json")).Error?.Code);
        // a failed build counts toward the day's builds too: a broken one cannot be asked for again and again
        Assert.Equal(1, await rig.H.Builds.CountSince(rig.Me.User.Id, ScreenTests.Noon.AddYears(-100)));
    }

    [Fact]
    public async Task A_build_the_server_stopped_in_the_middle_of_waits_again()
    {
        ScreenTests.Rig rig = await ScreenTests.Ready();
        rig.H.Builder.Hold = true;
        BuildView b = (await rig.H.StartBuild().Handle(rig.Me, rig.Thing.Id)).Value!;
        using CancellationTokenSource stop = new CancellationTokenSource();
        Task<bool> running = rig.H.Queue.RunNext(stop.Token);
        for (int i = 0; i < 200 && (await rig.H.Builds.ById(b.Id))!.State != BuildState.Running; i++)
        {
            await Task.Delay(10);
        }

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Equal(BuildState.Running, (await rig.H.Builds.ById(b.Id))!.State);

        Assert.Equal(1, await rig.H.Queue.Recover());

        FirmwareBuild waiting = (await rig.H.Builds.ById(b.Id))!;
        Assert.Equal(BuildState.Queued, waiting.State);
        Assert.Null(waiting.Started);
        Assert.Contains("The server stopped during this build", rig.H.Builder.LogOf(b.Id));
        rig.H.Builder.Hold = false;
        Assert.True(await rig.H.Queue.RunNext(CancellationToken.None));
        Assert.Equal(BuildState.Done, (await rig.H.Builds.ById(b.Id))!.State);
    }

    [Fact]
    public void A_build_names_itself_by_its_key_and_keeps_a_short_error()
    {
        string key = new string('a', 52) + "0123456789ab";
        FirmwareBuild b = FirmwareBuild.Queue(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "esp32", key, "0.1.0+aaaaaaaaaaaa", "", false, ScreenTests.Noon);

        b.Fail(new string('x', 1000), ScreenTests.Noon);

        Assert.Equal("aaaaaaaaaaaa", FirmwareBuild.IdOf(key));
        Assert.Equal(FirmwareBuild.MaxError, b.Error.Length);
        Assert.True(b.Over);
        Assert.Equal("failed", FirmwareQueue.StateWord(b.State));
    }

    [Fact]
    public async Task A_firmware_nobody_built_or_took_for_a_month_goes_unless_it_goes_over_the_air()
    {
        Harness h = new Harness();
        DateTimeOffset now = h.Clock.UtcNow;
        string old = new string('a', FirmwareBuild.KeyLength);
        string sent = new string('b', FirmwareBuild.KeyLength);
        string recent = new string('c', FirmwareBuild.KeyLength);
        Guid sentBuild = Guid.NewGuid();
        foreach ((Guid id, string key, int days) in new[] { (Guid.NewGuid(), old, 40), (sentBuild, sent, 40), (Guid.NewGuid(), recent, 5) })
        {
            FirmwareBuild b = FirmwareBuild.Queue(id, Guid.NewGuid(), Guid.NewGuid(), "esp32", key, "0.1.0", "", false, now.AddDays(-days));
            b.Finish(1000, now.AddDays(-days));
            await h.Builds.Add(b);
            h.Builder.Keep(key, 1000);
        }

        // the controller it goes to has been offline for weeks: its update still waits for it
        await h.Updates.Add(FirmwareUpdate.Ask(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), sentBuild, "0.1.0", "0.0.9", 1000, now.AddDays(-35)));
        int gone = await new ForgetOldBuilds(h.Builds, h.Updates, h.Builder, h.Clock, Options.Create(new FirmwareOptions())).Handle();
        Assert.Equal(1, gone);
        Assert.Null(h.Builder.Kept(old));
        Assert.NotNull(h.Builder.Kept(sent));
        Assert.NotNull(h.Builder.Kept(recent));
        Assert.Equal(now.AddDays(-30), h.Builder.Forgot!.Value.Before);
    }
}
