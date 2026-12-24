using System.Security.Cryptography;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Infrastructure;
using Owlos.Protocol;

namespace Owlos.Tests;

// docs/PROTOCOL.md 5 and 7 on the server's side, without a socket: who may say
// HELLO, which HELLO is taken, how links end and add up, the board's secret in its box.

public class BoardHelloTests
{
    private static Hello HelloOf(uint boot, uint count, byte reset = 1) =>
        new(boot, count, "esp32", "0.1.0", "test", new byte[] { 2, 0, 0, 0, 0, 1 }, reset, 0, 0, 1400);

    [Fact]
    public async Task Find_knows_no_controller_that_is_not_there()
    {
        Harness h = new Harness();
        (HelloKey? key, ErrorCode error) = await h.BoardHello().Find(Guid.NewGuid());
        Assert.Null(key);
        Assert.Equal(ErrorCode.UnknownController, error);
    }

    [Fact]
    public async Task Find_refuses_the_controller_of_a_blocked_owner()
    {
        Harness h = new Harness();
        (Authed admin, byte[] _) = await h.Admin();
        (User user, string token) = await h.Person();
        ThingWithToken t = await h.Enrol(await h.Authed(token));
        Assert.True((await new BlockUser(h.A).Handle(admin, user.Id, new BlockRequest("spam"), h.Caller)).Ok);
        (HelloKey? key, ErrorCode error) = await h.BoardHello().Find(t.Thing.Id);
        Assert.Null(key);
        Assert.Equal(ErrorCode.Refused, error);
    }

    [Fact]
    public async Task Find_says_wrong_key_for_a_controller_made_before_the_udp_protocol()
    {
        Harness h = new Harness();
        (User user, string _) = await h.Person();
        Thing old = Thing.Enrol(Guid.NewGuid(), user.Id, "Old", new byte[32], null!, h.Clock.UtcNow);   // its key_box is NULL in the database
        await h.Things.Add(old);
        (HelloKey? key, ErrorCode error) = await h.BoardHello().Find(old.Id);
        Assert.Null(key);
        Assert.Equal(ErrorCode.WrongKey, error);
    }

    [Fact]
    public async Task The_setup_line_carries_the_secret_the_key_box_opens_to()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        ThingWithToken t = await h.Enrol(await h.Authed(token));
        SetupLine line = SetupLine.Parse(t.SetupLine)!;
        (HelloKey? key, ErrorCode _) = await h.BoardHello().Find(t.Thing.Id);
        Assert.Equal(SetupLine.SecretBytes(line.Secret), key!.Secret);
        Assert.Equal(t.Token, line.Secret);                                    // the same secret is the HTTP report's bearer token
        Assert.Equal(t.Thing.Id, line.Id);
        Assert.Equal("owl.test", line.Host);                                   // Boards:PublicHost
        Assert.Equal(8845, line.Port);
    }

    [Fact]
    public async Task A_hello_whose_counters_are_not_later_than_the_last_one_taken_is_refused()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Guid id = (await h.Enrol(await h.Authed(token))).Thing.Id;
        Assert.NotNull(await h.BoardHello().Accept((await h.Things.ById(id))!, HelloOf(5, 2), null));
        Assert.Null(await h.BoardHello().Accept((await h.Things.ById(id))!, HelloOf(5, 2), null));     // the same HELLO, copied
        Assert.Null(await h.BoardHello().Accept((await h.Things.ById(id))!, HelloOf(5, 1), null));     // an older one
        Assert.Null(await h.BoardHello().Accept((await h.Things.ById(id))!, HelloOf(4, 9), null));     // an older boot, however many HELLOs
        ThingLink link = Assert.Single(h.Links.All);                           // none of them ended the live link
        Assert.True(link.IsOpen);
    }

    [Fact]
    public async Task A_later_hello_of_the_same_boot_ends_the_link_as_rejoined_and_one_of_a_new_boot_as_restarted()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Guid id = (await h.Enrol(await h.Authed(token))).Thing.Id;
        await h.BoardHello().Accept((await h.Things.ById(id))!, HelloOf(1, 1), null);
        h.Clock.Advance(TimeSpan.FromMinutes(5));
        await h.BoardHello().Accept((await h.Things.ById(id))!, HelloOf(1, 2), null);
        h.Clock.Advance(TimeSpan.FromMinutes(5));
        HelloTaken? third = await h.BoardHello().Accept((await h.Things.ById(id))!, HelloOf(2, 1, reset: 4), null);

        List<ThingLink> links = h.Links.All.OrderBy(l => l.Began).ToList();
        Assert.Equal(3, links.Count);
        Assert.False(links[0].Restarted);                                      // the very first HELLO restarts nothing
        Assert.Equal(LinkEnd.Rejoined, links[0].EndReason);
        Assert.False(links[1].Restarted);
        Assert.Equal(LinkEnd.Restarted, links[1].EndReason);
        Assert.True(links[2].Restarted);
        Assert.Equal(ResetReason.Panic, links[2].Reset);                      // esp_reset_reason_t 4
        Assert.Equal(ResetReason.Panic, third!.Thing.LastReset);
        Assert.True(third.DeclareNow);                                         // it has declared nothing yet
    }
}

public class BoardKeyTests
{
    [Fact]
    public void A_sealed_secret_opens_only_for_its_own_controller_and_only_with_the_same_pepper()
    {
        Harness h = new Harness();
        byte[] secret = RandomNumberGenerator.GetBytes(Packets.SecretSize);
        Guid id = Guid.NewGuid();
        byte[] box = h.BoardKeys.Seal(id, secret);
        Assert.Equal(secret, h.BoardKeys.Open(id, box));
        Assert.DoesNotContain(Convert.ToHexString(secret), Convert.ToHexString(box));
        Assert.Null(h.BoardKeys.Open(Guid.NewGuid(), box));                    // a box copied to another controller's row
        byte[] changed = box.ToArray();
        changed[^1] ^= 1;
        Assert.Null(h.BoardKeys.Open(id, changed));
        Assert.Null(new SealedBoardKeys(Harness.KeysOf(new byte[32])).Open(id, box));    // another server's pepper
    }

    [Fact]
    public async Task A_new_token_gives_a_new_secret_and_lets_the_board_count_its_hellos_from_one_again()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken t = await h.Enrol(me);
        await h.BoardHello().Accept((await h.Things.ById(t.Thing.Id))!, new Hello(9, 9, "esp32", "0.1.0", "", new byte[6], 1, 0, 0, 1400), null);
        ThingWithToken again = (await h.NewThingToken().Handle(me, t.Thing.Id, h.Caller)).Value!;
        Assert.NotEqual(t.Token, again.Token);
        (HelloKey? key, ErrorCode _) = await h.BoardHello().Find(t.Thing.Id);
        Assert.Equal(SetupLine.SecretBytes(again.Token), key!.Secret);
        HelloTaken? taken = await h.BoardHello().Accept(key.Thing, new Hello(1, 1, "esp32", "0.1.0", "", new byte[6], 1, 0, 0, 1400), null);
        Assert.NotNull(taken);                                                 // a board set up again starts from boot 1
    }
}

public class ConnectionSummaryTests
{
    [Fact]
    public void The_summary_adds_up_the_online_time_the_drops_and_the_restarts_of_the_days_asked()
    {
        DateTimeOffset now = new DateTimeOffset(2030, 1, 8, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset from = now.AddDays(-1);
        Thing t = Thing.Enrol(Guid.NewGuid(), Guid.NewGuid(), "Kitchen", new byte[32], new byte[1], from);
        t.Heard(now);

        // Began before the window, silent an hour into it: one hour counts, one drop.
        ThingLink a = ThingLink.Open(t.Id, from.AddHours(-2), 1, false, "", "0.1.0", null);
        a.Heard(from.AddHours(1), false);
        a.End(from.AddHours(1).AddMinutes(1), LinkEnd.Silent);
        // Three hours, then the board restarted: no drop.
        ThingLink b = ThingLink.Open(t.Id, from.AddHours(2), 1, false, "", "0.1.0", null);
        b.End(from.AddHours(5), LinkEnd.Restarted);
        // After a panic, and still open: online until now.
        ThingLink c = ThingLink.Open(t.Id, from.AddHours(5), 2, true, ResetReason.Panic, "0.1.0", null);
        c.Heard(now, false);

        ConnectionView v = GetConnection.Summary(t, new[] { c, b, a }, 1, from, now, TimeSpan.FromSeconds(60));
        Assert.True(v.Online);
        Assert.Equal(23.0 / 24.0, v.OnlineShare, 6);                           // 1 + 3 + 19 hours of 24
        Assert.Equal(1, v.Drops);
        Assert.Equal(1, v.Restarts);
        Assert.Equal(1, v.Faults);
        Assert.Equal(1, v.RestartsBy[ResetReason.Panic]);
        Assert.True(v.Links[0].Fault);
    }
}

public class BoardReportTests
{
    [Fact]
    public void Wishes_become_entries_by_the_declared_number_and_only_for_writable_values()
    {
        IReadOnlyList<DeclaredValue> declared = new[]
        {
            new DeclaredValue("dht1", "temperature", ValueKind.Float, false, "C"),
            new DeclaredValue("relay1", "on", ValueKind.Bool, true, ""),
            new DeclaredValue("led1", "level", ValueKind.Int, true, "%"),
        };
        IReadOnlyList<ValueEntry> wishes = BoardReport.Wishes(declared, new[]
        {
            new DesiredView("relay1", "on", "true"),
            new DesiredView("dht1", "temperature", "30"),                      // not writable: no wish goes
            new DesiredView("led1", "level", "seventy"),                       // not an int: no wish goes
            new DesiredView("gone1", "on", "true"),                            // not declared
        });
        ValueEntry only = Assert.Single(wishes);
        Assert.Equal(1, only.Number);
        Assert.True(only.Value.Bool);
    }
}

public class ThingLeftTests
{
    [Fact]
    public void A_thing_whose_link_ended_is_offline_at_once_and_online_again_when_it_is_heard()
    {
        DateTimeOffset now = new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
        TimeSpan window = TimeSpan.FromSeconds(60);
        Thing t = Thing.Enrol(Guid.NewGuid(), Guid.NewGuid(), "Kitchen", new byte[32], new byte[1], now);
        t.Heard(now);
        Assert.True(t.IsOnline(now.AddSeconds(1), window));
        t.Left(now.AddSeconds(1));                                             // it said goodbye
        Assert.False(t.IsOnline(now.AddSeconds(2), window));
        t.Left(now);                                                           // an earlier end never moves it back
        Assert.Equal(now.AddSeconds(1), t.LeftAt);
        t.Heard(now.AddSeconds(5));                                            // its next HELLO
        Assert.True(t.IsOnline(now.AddSeconds(6), window));
    }
}
