using System.Security.Cryptography;
using Owlos.Application;
using Owlos.Domain;
using Owlos.FakeBoard;
using Owlos.Protocol;

namespace Owlos.Tests;

// docs/PROTOCOL.md over real UDP on 127.0.0.1: the server's gateway and a
// board in C# (tests/FakeBoard), the stores in memory.

public class GatewayHelloTests
{
    [Fact]
    public async Task A_board_says_hello_declares_reports_and_pings_and_its_controller_is_online()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line);
        Assert.True(await board.Until(b => b.Reports >= 1 && b.Pings >= 1, GatewayRig.Wait));
        Assert.Equal(1, board.Welcomes);
        Assert.True(board.LastWelcome!.Declare);                               // the server knew none of its values
        Assert.Equal(1, board.Declares);

        Thing kept = (await rig.H.Things.ById(t.Thing.Id))!;
        Assert.Equal("esp32", kept.Chip);
        Assert.Equal("0.1.0-fake", kept.Firmware);
        Assert.Equal("fake board", kept.Board);
        Assert.Equal("02:0f:a4:00:00:01", kept.Mac);
        Assert.Equal(ResetReason.PowerOn, kept.LastReset);
        Assert.Equal(5, Declaration.FromEntries(kept.Declared).Count);
        Assert.True(await GatewayRig.Until(async () => (await rig.Property(t.Thing.Id, "dht1", "temperature"))?.Value == "21.5"));
        Assert.True(await GatewayRig.Until(async () => (await rig.Property(t.Thing.Id, "sys", "rssi"))?.Value == "-61"));   // from its PING

        ThingLink link = Assert.Single(rig.LinksOf(t.Thing.Id));
        Assert.True(link.IsOpen);
        Assert.Equal(1u, link.Boot);
        Assert.False(link.Restarted);                                          // the first link has nothing to restart from
        Assert.Equal("fakenet", link.Ssid);
        Assert.Equal("192.168.1.50", link.Ip);
        Assert.True(link.Packets >= 3);
    }

    [Fact]
    public async Task A_board_that_says_hello_again_with_the_same_values_is_not_asked_to_declare()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line);
        Assert.True(await board.Until(b => b.Reports >= 1, GatewayRig.Wait));
        board.Restart();
        Assert.True(await board.Until(b => b.Welcomes == 2 && b.Reports >= 2, GatewayRig.Wait));
        Assert.False(board.LastWelcome!.Declare);                              // its HELLO's declaration CRC is the one kept
        Assert.Equal(1, board.Declares);
    }

    [Fact]
    public async Task A_board_the_server_does_not_know_is_told_so_and_stops()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        string secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        BoardClient board = rig.Board(new SetupLine("127.0.0.1", rig.Port, Guid.NewGuid(), secret));
        Assert.True(await board.Until(b => b.Stage == BoardStage.Stopped, GatewayRig.Wait));
        Assert.Equal(ErrorCode.UnknownController, board.LastError);
        Assert.Empty(rig.H.Links.All);
    }

    [Fact]
    public async Task A_board_with_a_wrong_secret_is_told_wrong_key()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        string other = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        BoardClient board = rig.Board(line with { Secret = other });
        Assert.True(await board.Until(b => b.Stage == BoardStage.Stopped, GatewayRig.Wait));
        Assert.Equal(ErrorCode.WrongKey, board.LastError);
        Assert.Null((await rig.H.Things.ById(t.Thing.Id))!.LastSeen);         // nothing of it was taken
    }
}

public class GatewaySessionTests
{
    [Fact]
    public async Task A_wish_from_the_panel_reaches_the_board_at_once_and_its_report_carries_it_out()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line);
        Assert.True(await GatewayRig.Until(async () => await rig.Property(t.Thing.Id, "relay1", "on") is not null));

        Result<PropertyView> set = await new SetProperty(rig.H.A).Handle(rig.Me, t.Thing.Id, "relay1", "on", new SetPropertyRequest("true"), rig.H.Caller);
        Assert.True(set.Ok, set.Error?.Code);
        Assert.True(await board.Until(b => b.Get("relay1", "on")?.Bool == true, GatewayRig.Wait));   // a SET, not the next report's ACK
        Assert.True(await GatewayRig.Until(async () =>
        {
            ThingProperty? p = await rig.Property(t.Thing.Id, "relay1", "on");
            return p?.Value == "true" && p.Desired is null;                     // reported back: the wish is done
        }));
    }

    [Fact]
    public async Task A_wiring_set_in_the_panel_goes_to_the_board_and_the_server_knows_it_runs_it()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line);
        Assert.True(await board.Until(b => b.Reports >= 1, GatewayRig.Wait));
        using LiveSubscription news = rig.H.Live.Subscribe(rig.Me.User.Id);

        Result<WiringOutcome> r = await rig.H.SetWiring().Handle(rig.Me, t.Thing.Id, Wirings.DhtAndRelay(), rig.H.Caller);
        Assert.NotNull(r.Value!.Wiring);
        Assert.True(await board.Until(b => b.WiringsTaken == 1, GatewayRig.Wait));
        Thing kept = (await rig.H.Things.ById(t.Thing.Id))!;
        Assert.Equal((uint)kept.WiringCrc, board.WiringCrc);
        Assert.Equal(new[] { "dht1", "relay1" }, board.Devices.Select(d => d.Id));
        Assert.Equal(4, board.Devices[0].Pins.Single(p => p.Role == "data").Gpio);
        Assert.True(await GatewayRig.Until(async () => (await rig.H.Things.ById(t.Thing.Id))!.BoardWiringCrc == kept.WiringCrc));
        Assert.True(await GatewayRig.Until(() => Drain(news).Any(e => e.Kind == LiveKind.WiringTaken)));
    }

    [Fact]
    public async Task A_board_that_comes_online_after_its_wiring_was_set_gets_it_at_once()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        Result<WiringOutcome> r = await rig.H.SetWiring().Handle(rig.Me, t.Thing.Id, Wirings.DhtAndRelay(), rig.H.Caller);
        Assert.NotNull(r.Value!.Wiring);

        BoardClient board = rig.Board(line);
        Assert.True(await board.Until(b => b.WiringsTaken == 1, GatewayRig.Wait));
        Assert.NotEqual(0u, board.WiringCrc);                                  // two devices: a wiring, not none
        board.Restart();
        Assert.True(await board.Until(b => b.Welcomes == 2 && b.Reports >= 2, GatewayRig.Wait));
        Assert.Equal(board.WiringCrc, board.LastWelcome!.Wiring);              // the same on both sides now: no transfer
        Assert.Equal(1, board.WiringsTaken);
    }

    [Fact]
    public async Task A_board_restarting_ends_its_link_as_restarted_and_the_new_one_says_why()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line);
        Assert.True(await board.Until(b => b.Reports >= 1, GatewayRig.Wait));
        board.Restart();
        Assert.True(await board.Until(b => b.Welcomes == 2, GatewayRig.Wait));
        Assert.True(await GatewayRig.Until(() => rig.LinksOf(t.Thing.Id).Count == 2));
        IReadOnlyList<ThingLink> links = rig.LinksOf(t.Thing.Id);
        Assert.Equal(LinkEnd.Restarted, links[0].EndReason);
        Assert.True(links[1].IsOpen);
        Assert.True(links[1].Restarted);
        Assert.Equal(2u, links[1].Boot);
        Assert.Equal(ResetReason.Software, links[1].Reset);
    }

    [Fact]
    public async Task A_board_that_leaves_ends_its_link_as_bye_and_is_offline()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line);
        Assert.True(await board.Until(b => b.Reports >= 1, GatewayRig.Wait));
        using LiveSubscription news = rig.H.Live.Subscribe(rig.Me.User.Id);
        board.Leave();
        Assert.True(await GatewayRig.Until(() => rig.LinksOf(t.Thing.Id).Single().EndReason == LinkEnd.Bye));
        Assert.True(await GatewayRig.Until(() => Drain(news).Any(e => e.Kind == LiveKind.Offline && e.Value == LinkEnd.Bye)));
        Thing gone = (await rig.H.Things.ById(t.Thing.Id))!;
        Assert.False(gone.IsOnline(rig.H.Clock.UtcNow, TimeSpan.FromSeconds(60)));          // offline at once, though it was heard a moment ago
        Assert.Equal(0, rig.Gateway.Table.Count);
    }

    [Fact]
    public async Task A_silent_board_is_offline_after_the_online_window_and_its_link_ends_at_its_last_packet()
    {
        await using GatewayRig rig = await GatewayRig.Start(onlineSeconds: 2);
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line);
        Assert.True(await board.Until(b => b.Reports >= 1, GatewayRig.Wait));
        board.LossOut = 1;                                                     // its WiFi is gone: nothing it sends arrives
        Assert.True(await GatewayRig.Until(() => !rig.LinksOf(t.Thing.Id).Single().IsOpen));
        ThingLink link = rig.LinksOf(t.Thing.Id).Single();
        Assert.Equal(LinkEnd.Silent, link.EndReason);
        Assert.Equal(link.LastHeard, link.Ended);                              // not when the server noticed: when it last heard it
    }

    [Fact]
    public async Task A_new_key_ends_the_session_and_the_board_hears_wrong_key()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line);
        Assert.True(await board.Until(b => b.Reports >= 1, GatewayRig.Wait));
        Assert.True((await rig.H.NewThingToken().Handle(rig.Me, t.Thing.Id, rig.H.Caller)).Ok);
        Assert.True(await board.Until(b => b.Stage == BoardStage.Stopped, GatewayRig.Wait));
        Assert.Equal(ErrorCode.WrongKey, board.LastError);
        Assert.True(await GatewayRig.Until(() => rig.LinksOf(t.Thing.Id).Single().EndReason == LinkEnd.KeyChanged));
    }

    [Fact]
    public async Task After_the_server_starts_again_a_board_hears_no_session_and_says_hello_at_once()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line);
        Assert.True(await board.Until(b => b.Reports >= 1, GatewayRig.Wait));
        await rig.RestartGateway();
        Assert.True(await board.Until(b => b.Welcomes == 2, GatewayRig.Wait));
        IReadOnlyList<ThingLink> links = rig.LinksOf(t.Thing.Id);
        Assert.Equal(LinkEnd.ServerStopped, links[0].EndReason);
        Assert.False(links[^1].Restarted);                                     // the board did not restart: the server did
    }

    [Fact]
    public async Task With_a_tenth_of_the_packets_lost_both_ways_the_board_still_declares_reports_and_takes_its_wiring()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken t, SetupLine line) = await rig.Enrol();
        BoardClient board = rig.Board(line, start: false);
        board.LossOut = 0.1;
        board.LossIn = 0.1;
        rig.Start(board);
        Assert.True(await board.Until(b => b.Reports >= 3, GatewayRig.Wait));
        Result<WiringOutcome> r = await rig.H.SetWiring().Handle(rig.Me, t.Thing.Id, Wirings.Many(), rig.H.Caller);
        Assert.NotNull(r.Value!.Wiring);
        Assert.True(await board.Until(b => b.WiringsTaken >= 1, GatewayRig.Wait));
        Assert.Equal((uint)(await rig.H.Things.ById(t.Thing.Id))!.WiringCrc, board.WiringCrc);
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

public class GatewayMeshTests
{
    [Fact]
    public async Task A_child_board_reaches_the_server_through_its_gateway_and_its_link_names_the_gateway()
    {
        await using GatewayRig rig = await GatewayRig.Start();
        (ThingWithToken g, SetupLine gl) = await rig.Enrol("Hall");
        (ThingWithToken c, SetupLine cl) = await rig.Enrol("Shed");
        BoardClient gateway = rig.Board(gl, mac: 1);
        BoardClient child = gateway.Child(cl, BoardSetup.Esp32(2));
        GatewayRig.Usual(child);
        rig.Start(child);
        Assert.True(await child.Until(b => b.Reports >= 1, GatewayRig.Wait));
        Assert.True(await GatewayRig.Until(async () => (await rig.Property(c.Thing.Id, "dht1", "temperature"))?.Value == "21.5"));
        ThingLink link = rig.LinksOf(c.Thing.Id).Single();
        Assert.Equal(g.Thing.Id, link.GatewayId);
        Assert.Null(rig.LinksOf(g.Thing.Id).Single().GatewayId);

        // The other way too: a wish for the child goes into the gateway's session, and out to the child.
        Result<PropertyView> set = await new SetProperty(rig.H.A).Handle(rig.Me, c.Thing.Id, "relay1", "on", new SetPropertyRequest("true"), rig.H.Caller);
        Assert.True(set.Ok, set.Error?.Code);
        Assert.True(await child.Until(b => b.Get("relay1", "on")?.Bool == true, GatewayRig.Wait));
        Assert.False(gateway.Get("relay1", "on")!.Value.Bool);                 // the gateway's own relay stays as it was
    }
}

/// <summary>Wirings for the tests, as the panel's form sends them.</summary>
public static class Wirings
{
    public static WiringRequest DhtAndRelay() => new("esp32", new[]
    {
        new DeviceRequest("dht1", "dht", "Kitchen air", "own", new Dictionary<string, int> { ["data"] = 4 }, null),
        new DeviceRequest("relay1", "relay", "Lamp", "own", new Dictionary<string, int> { ["out"] = 5 }, null),
    });

    /// <summary>Enough devices for a wiring of a few hundred bytes.</summary>
    public static WiringRequest Many()
    {
        int[] free = { 4, 5, 13, 14, 16, 17, 18, 19, 21, 22, 23, 25, 26, 27, 32, 33 };
        List<DeviceRequest> devices = new List<DeviceRequest>();
        for (int i = 0; i < free.Length; i++)
        {
            devices.Add(new DeviceRequest("relay" + (i + 1), "relay", "Relay number " + (i + 1), "own", new Dictionary<string, int> { ["out"] = free[i] }, null));
        }

        return new WiringRequest("esp32", devices);
    }
}
