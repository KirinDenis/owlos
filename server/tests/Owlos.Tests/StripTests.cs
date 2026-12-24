using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Tests;

// GET /api/things/strips (GetStrips): the list's strip of each controller - its
// times online cut to the window, oldest first, a restart marked where it began.

public class StripTests
{
    [Fact]
    public void A_strip_is_the_links_cut_to_its_window_oldest_first_with_the_restarts_inside_it()
    {
        DateTimeOffset now = new DateTimeOffset(2030, 1, 8, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset from = now.AddHours(-24);
        Guid thing = Guid.NewGuid();
        // Ended before the window began: not in the strip.
        ThingLink old = ThingLink.Open(thing, from.AddHours(-9), 1, false, "", "0.1.0", null);
        old.Heard(from.AddHours(-5), false);
        old.End(from.AddHours(-5), LinkEnd.Silent);
        // Began before the window, after a restart: cut at the window's start, its restart left out.
        ThingLink a = ThingLink.Open(thing, from.AddHours(-3), 1, true, ResetReason.PowerOn, "0.1.0", null);
        a.Heard(from.AddHours(2), false);
        a.End(from.AddHours(2).AddSeconds(40), LinkEnd.Silent);                // silent: it ends at its last packet
        // A brownout inside the window, still open: until now.
        ThingLink b = ThingLink.Open(thing, from.AddHours(3), 2, true, ResetReason.Brownout, "0.1.0", null);
        b.Heard(now.AddSeconds(-5), false);

        IReadOnlyList<StripSpan> spans = GetStrips.Spans(new[] { b, a, old }, from, now, true);
        Assert.Equal(2, spans.Count);
        Assert.Equal(from, spans[0].From);
        Assert.Equal(from.AddHours(2), spans[0].To);
        Assert.False(spans[0].Restarted);
        Assert.Equal(from.AddHours(3), spans[1].From);
        Assert.Equal(now, spans[1].To);                                          // open while online: until now
        Assert.True(spans[1].Restarted);
        Assert.True(spans[1].Fault);                                             // nobody chose a brownout
    }

    [Fact]
    public void An_open_link_of_an_offline_controller_ends_at_its_last_packet()
    {
        DateTimeOffset now = new DateTimeOffset(2030, 1, 8, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset from = now.AddHours(-24);
        ThingLink l = ThingLink.Open(Guid.NewGuid(), from.AddHours(1), 1, false, "", "0.1.0", null);
        l.Heard(from.AddHours(4), false);

        StripSpan only = Assert.Single(GetStrips.Spans(new[] { l }, from, now, false));
        Assert.Equal(from.AddHours(4), only.To);
        Assert.False(only.Restarted);
    }

    [Fact]
    public async Task Each_of_my_controllers_has_its_strip_and_no_one_elses_is_there()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken kitchen = await h.Enrol(me, "Kitchen");
        ThingWithToken garage = await h.Enrol(me, "Garage");
        (User _, string otherToken) = await h.Person("other@example.com");
        ThingWithToken theirs = await h.Enrol(await h.Authed(otherToken), "Theirs");
        ThingLink l = ThingLink.Open(kitchen.Thing.Id, h.Clock.UtcNow.AddHours(-1), 1, false, "", "0.1.0", null);
        l.Heard(h.Clock.UtcNow, false);
        await h.Links.Add(l);

        GetStrips strips = new GetStrips(h.A, h.Links, h.ThingsOptions);
        IReadOnlyList<StripView> mine = (await strips.Handle(me, 24)).Value!;
        Assert.Equal(2, mine.Count);
        Assert.Single(mine.Single(s => s.Thing == kitchen.Thing.Id).Spans);
        Assert.Empty(mine.Single(s => s.Thing == garage.Thing.Id).Spans);       // never connected
        Assert.DoesNotContain(mine, s => s.Thing == theirs.Thing.Id);
        Assert.Equal(Errors.BadRequest, (await strips.Handle(me, 0)).Error?.Code);
        Assert.Equal(Errors.BadRequest, (await strips.Handle(me, GetStrips.MaxHours + 1)).Error?.Code);
    }
}
