using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Tests;

// README.md 6: things - enrol, report, wishes, the history - with the ports in memory.

public class EnrolTests
{
    [Fact]
    public async Task A_verified_person_enrols_a_thing_and_gets_its_token_once()
    {
        Harness h = new Harness();
        (User user, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken t = await h.Enrol(me, "  Kitchen  ");
        Assert.Equal("Kitchen", t.Thing.Name);
        Assert.False(t.Thing.Online);                                          // it has not reported yet
        Assert.True(t.Token.Length >= 40);
        Thing kept = (await h.Things.ById(t.Thing.Id))!;
        Assert.Equal(user.Id, kept.OwnerId);
        Assert.Equal(Accounts.HashToken(t.Token), kept.TokenHash);             // only the hash is kept
        Assert.DoesNotContain(h.Activity.All, e => (e.Detail ?? "").Contains(t.Token));
        IReadOnlyList<ThingView> mine = (await new ListThings(h.A, h.ThingsOptions).Handle(me)).Value!;
        Assert.Single(mine);
    }

    [Fact]
    public async Task An_unverified_person_enrols_nothing()
    {
        Harness h = new Harness();
        await h.Register("fresh@example.com");
        Authed me = await h.Authed((await h.Login("fresh@example.com")).Value!.Token);
        Result<ThingWithToken> r = await h.EnrolThing().Handle(me, new EnrolRequest("Kitchen"), h.Caller);
        Assert.Equal(Errors.NotVerified, r.Error?.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad\u0001name")]
    public async Task A_thing_needs_a_name(string? name)
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Result<ThingWithToken> r = await h.EnrolThing().Handle(await h.Authed(token), new EnrolRequest(name), h.Caller);
        Assert.Equal(Errors.BadName, r.Error?.Code);
    }

    [Fact]
    public async Task One_person_has_so_many_things_at_most()
    {
        Harness h = new Harness(things: new ThingsOptions { MaxThingsPerPerson = 2 });
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        await h.Enrol(me, "One");
        await h.Enrol(me, "Two");
        Result<ThingWithToken> r = await h.EnrolThing().Handle(me, new EnrolRequest("Three"), h.Caller);
        Assert.Equal(Errors.TooMany, r.Error?.Code);
    }

    [Fact]
    public async Task Another_persons_thing_is_not_found_for_every_call()
    {
        Harness h = new Harness();
        (User _, string a) = await h.Person("a@example.com");
        (User _, string b) = await h.Person("b@example.com");
        ThingWithToken t = await h.Enrol(await h.Authed(a));
        Authed other = await h.Authed(b);
        Guid id = t.Thing.Id;
        Assert.Equal(Errors.NotFound, (await new GetThing(h.A, h.ThingsOptions).Handle(other, id)).Error?.Code);
        Assert.Equal(Errors.NotFound, (await new RenameThing(h.A, h.ThingsOptions).Handle(other, id, new RenameThingRequest("Mine"), h.Caller)).Error?.Code);
        Assert.Equal(Errors.NotFound, (await new DeleteThing(h.A).Handle(other, id, h.Caller)).Error?.Code);
        Assert.Equal(Errors.NotFound, (await h.NewThingToken().Handle(other, id, h.Caller)).Error?.Code);
        Assert.Equal(Errors.NotFound, (await new SetProperty(h.A).Handle(other, id, "led", "on", new SetPropertyRequest("true"), h.Caller)).Error?.Code);
        Assert.Equal(Errors.NotFound, (await new GetReadings(h.A, h.Readings, h.ThingsOptions).Handle(other, id, "bme280", "temperature", 24)).Error?.Code);
        Assert.Empty((await new ListThings(h.A, h.ThingsOptions).Handle(other)).Value!);
        Assert.NotNull(await h.Things.ById(id));                               // still there, untouched
    }

    [Fact]
    public async Task A_new_token_ends_the_old_one_at_once()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken t = await h.Enrol(me);
        ThingWithToken again = (await h.NewThingToken().Handle(me, t.Thing.Id, h.Caller)).Value!;
        Assert.NotEqual(t.Token, again.Token);
        Assert.Equal(Errors.BadThingToken, (await new AuthenticateThing(h.A).Handle(t.Token)).Error?.Code);
        Assert.True((await new AuthenticateThing(h.A).Handle(again.Token)).Ok);
    }

    [Fact]
    public async Task A_deleted_thing_signs_in_no_more_and_takes_its_properties()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken t = await h.Enrol(me);
        await h.Report(t.Token, new ReportedProperty("led", "on", "bool", "write", "", "false"));
        Assert.True((await new DeleteThing(h.A).Handle(me, t.Thing.Id, h.Caller)).Ok);
        Assert.Equal(Errors.BadThingToken, (await new AuthenticateThing(h.A).Handle(t.Token)).Error?.Code);
        Assert.Empty(await h.Things.Properties(t.Thing.Id));
    }

    [Fact]
    public async Task A_deleted_account_takes_its_things_and_a_blocked_ones_things_are_refused()
    {
        Harness h = new Harness();
        (User user, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken kept = await h.Enrol(me, "Kept");
        (Authed admin, byte[] _) = await h.Admin();
        Assert.True((await new BlockUser(h.A).Handle(admin, user.Id, new BlockRequest("test"), h.Caller)).Ok);
        Assert.Equal(Errors.Blocked, (await new AuthenticateThing(h.A).Handle(kept.Token)).Error?.Code);
        Assert.True((await new UnblockUser(h.A).Handle(admin, user.Id, h.Caller)).Ok);
        Assert.True((await new AuthenticateThing(h.A).Handle(kept.Token)).Ok);

        (User _, string token2) = await h.Person("leaving@example.com");
        Authed leaving = await h.Authed(token2);
        ThingWithToken gone = await h.Enrol(leaving, "Gone");
        Assert.True((await h.DeleteAccount().Handle(leaving, new DeleteAccountRequest(Harness.Password), h.Caller)).Ok);
        Assert.Null(await h.Things.ById(gone.Thing.Id));
        Assert.Equal(Errors.BadThingToken, (await new AuthenticateThing(h.A).Handle(gone.Token)).Error?.Code);
        Assert.NotNull(await h.Things.ById(kept.Thing.Id));                    // another's things stay
    }
}

public class ReportTests
{
    private static ReportedProperty Temperature(string value = "21.5") => new("bme280", "temperature", "float", "read", "C", value);

    private static ReportedProperty Led(string value = "false") => new("led", "on", "bool", "write", "", value);

    private static async Task<(Harness H, Authed Me, ThingWithToken T)> Ready(ThingsOptions? options = null)
    {
        Harness h = new Harness(things: options);
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        return (h, me, await h.Enrol(me));
    }

    [Fact]
    public async Task A_report_keeps_the_properties_the_board_and_the_numbers()
    {
        (Harness h, Authed me, ThingWithToken t) = await Ready();
        Result<ReportAnswer> r = await h.Report(t.Token, Temperature(), Led(), new ReportedProperty("wifi", "ssid", "text", null, null, "home"));
        Assert.True(r.Ok, r.Error?.Code);
        Assert.Empty(r.Value!.Desired);
        Assert.Equal(10, r.Value.ReportEverySeconds);
        ThingCardView card = (await new GetThing(h.A, h.ThingsOptions).Handle(me, t.Thing.Id)).Value!;
        Assert.True(card.Thing.Online);
        Assert.Equal("esp32s3", card.Thing.Board);
        Assert.Equal(new[] { "bme280.temperature", "led.on", "wifi.ssid" }, card.Properties.Select(p => p.Driver + "." + p.Name));
        PropertyView ssid = card.Properties.Single(p => p.Name == "ssid");
        Assert.Equal("read", ssid.Access);                                     // no access: read
        Assert.Equal("", ssid.Unit);
        Assert.Equal(2, h.Readings.Count);                                     // the float and the bool, not the text
        h.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.False((await new GetThing(h.A, h.ThingsOptions).Handle(me, t.Thing.Id)).Value!.Thing.Online);
    }

    [Fact]
    public async Task A_thing_of_more_numbers_than_its_day_holds_keeps_each_less_often_never_none()
    {
        // two numbers fit at one a minute; four come: each every two minutes
        (Harness h, Authed _, ThingWithToken t) = await Ready(new ThingsOptions { ReadingsPerDay = 2 * 1440 });
        ReportedProperty[] four =
        {
            new ReportedProperty("a", "x", "float", "read", "", "1"), new ReportedProperty("b", "x", "float", "read", "", "2"),
            new ReportedProperty("c", "x", "int", "read", "", "3"), new ReportedProperty("d", "x", "bool", "read", "", "true"),
        };
        Assert.True((await h.Report(t.Token, four)).Ok);
        Assert.Equal(4, h.Readings.Count);
        h.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.True((await h.Report(t.Token, four)).Ok);
        Assert.Equal(4, h.Readings.Count);                                     // a minute on: not yet
        h.Clock.Advance(TimeSpan.FromSeconds(60));
        Assert.True((await h.Report(t.Token, four)).Ok);
        Assert.Equal(8, h.Readings.Count);                                     // two minutes on: each again
        Assert.Equal(TimeSpan.FromSeconds(60), new ThingsOptions().ReadingEveryFor(20));   // a usual board keeps its minute
    }

    [Theory]
    [InlineData("int", "42", "42")]
    [InlineData("int", " -7 ", "-7")]
    [InlineData("float", "21.50", "21.5")]
    [InlineData("float", "1e3", "1000")]
    [InlineData("bool", "TRUE", "true")]
    [InlineData("bool", "0", "false")]
    [InlineData("text", "  hello  ", "hello")]
    public async Task Values_are_kept_in_one_spelling(string type, string value, string kept)
    {
        (Harness h, Authed me, ThingWithToken t) = await Ready();
        Assert.True((await h.Report(t.Token, new ReportedProperty("d", "p", type, "read", "", value))).Ok);
        Assert.Equal(kept, (await h.Things.Property(t.Thing.Id, "d", "p"))!.Value);
    }

    [Theory]
    [InlineData("BME280", "temperature", "float", "1")]                      // ids are small letters
    [InlineData("bme280", "1st", "float", "1")]                              // starting with a letter
    [InlineData("bme-280", "t", "float", "1")]
    [InlineData("", "t", "float", "1")]
    [InlineData("d", "p", "number", "1")]                                    // no such type
    [InlineData("d", "p", "int", "1.5")]                                     // not of its type
    [InlineData("d", "p", "int", "seven")]
    [InlineData("d", "p", "float", "NaN")]
    [InlineData("d", "p", "float", "Infinity")]
    [InlineData("d", "p", "bool", "maybe")]
    [InlineData("d", "p", "text", null)]
    public async Task One_bad_property_refuses_the_whole_report(string driver, string name, string type, string? value)
    {
        (Harness h, Authed _, ThingWithToken t) = await Ready();
        Result<ReportAnswer> r = await h.Report(t.Token, Temperature(), new ReportedProperty(driver, name, type, "read", "", value));
        Assert.False(r.Ok);
        Assert.Contains(r.Error!.Code, new[] { Errors.BadProperty, Errors.BadValue });
        Assert.Empty(await h.Things.Properties(t.Thing.Id));                   // not even the good one
        Assert.Equal(0, h.Readings.Count);
    }

    [Fact]
    public async Task A_report_names_each_property_once_and_carries_so_many_at_most()
    {
        (Harness h, Authed _, ThingWithToken t) = await Ready(new ThingsOptions { MaxProperties = 3 });
        Assert.Equal(Errors.BadProperty, (await h.Report(t.Token, Temperature(), Temperature("22"))).Error?.Code);
        ReportedProperty[] four = Enumerable.Range(1, 4).Select(i => new ReportedProperty("d", "p" + i, "int", "read", "", "1")).ToArray();
        Assert.Equal(Errors.BadProperty, (await h.Report(t.Token, four)).Error?.Code);
        Assert.True((await h.Report(t.Token, four[..3])).Ok);
        // Known ones and new ones together: still three at most.
        Assert.Equal(Errors.BadProperty, (await h.Report(t.Token, four[3])).Error?.Code);
        Assert.True((await h.Report(t.Token, four[0])).Ok);
    }

    [Fact]
    public async Task A_long_or_strange_board_name_is_refused()
    {
        (Harness h, Authed _, ThingWithToken t) = await Ready();
        Thing thing = await h.ThingOf(t.Token);
        ReportThing report = h.ReportThing();
        Assert.Equal(Errors.BadRequest, (await report.Handle(thing, new ReportRequest(new string('x', 41), "1.0", null))).Error?.Code);
        Assert.Equal(Errors.BadRequest, (await report.Handle(thing, new ReportRequest("esp32", "1.\n0", null))).Error?.Code);
        Assert.True((await report.Handle(thing, new ReportRequest(null, null, null))).Ok);   // nothing reported is no fault
    }

    [Fact]
    public async Task At_most_one_reading_a_minute_goes_into_the_history()
    {
        (Harness h, Authed me, ThingWithToken t) = await Ready();
        for (int i = 0; i < 12; i++)
        {
            Assert.True((await h.Report(t.Token, Temperature((20 + i).ToString()))).Ok);
            h.Clock.Advance(TimeSpan.FromSeconds(10));
        }

        IReadOnlyList<ReadingView> history = (await new GetReadings(h.A, h.Readings, h.ThingsOptions).Handle(me, t.Thing.Id, "bme280", "temperature", 1)).Value!;
        Assert.Equal(new[] { 20.0, 26.0 }, history.Select(r => r.Value));      // at 0 s and at 60 s
        Assert.Equal("31", (await h.Things.Property(t.Thing.Id, "bme280", "temperature"))!.Value);   // the value itself is always the last
    }

    [Fact]
    public async Task The_history_is_the_newest_oldest_first_within_its_hours()
    {
        (Harness h, Authed me, ThingWithToken t) = await Ready(new ThingsOptions { MaxReadings = 3 });
        for (int i = 0; i < 5; i++)
        {
            await h.Report(t.Token, Temperature(i.ToString()));
            h.Clock.Advance(TimeSpan.FromMinutes(30));
        }

        GetReadings readings = new GetReadings(h.A, h.Readings, h.ThingsOptions);
        Assert.Equal(new[] { 2.0, 3.0, 4.0 }, (await readings.Handle(me, t.Thing.Id, "bme280", "temperature", 24)).Value!.Select(r => r.Value));
        Assert.Equal(new[] { 3.0, 4.0 }, (await readings.Handle(me, t.Thing.Id, "bme280", "temperature", 1)).Value!.Select(r => r.Value));
        Assert.Equal(Errors.BadRequest, (await readings.Handle(me, t.Thing.Id, "bme280", "temperature", 0)).Error?.Code);
        Assert.Equal(Errors.BadRequest, (await readings.Handle(me, t.Thing.Id, "bme280", "temperature", 90 * 24 + 1)).Error?.Code);
    }
}

public class WishTests
{
    private static async Task<(Harness H, Authed Me, ThingWithToken T)> Reported()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken t = await h.Enrol(me);
        Assert.True((await h.Report(t.Token, new ReportedProperty("led", "on", "bool", "write", "", "false"),
                                    new ReportedProperty("bme280", "temperature", "float", "read", "C", "21.5"))).Ok);
        return (h, me, t);
    }

    private static Task<Result<PropertyView>> Set(Harness h, Authed me, ThingWithToken t, string driver, string name, string? value) =>
        new SetProperty(h.A).Handle(me, t.Thing.Id, driver, name, new SetPropertyRequest(value), h.Caller);

    [Fact]
    public async Task A_wish_goes_out_with_the_answer_until_the_board_reports_it_done()
    {
        (Harness h, Authed me, ThingWithToken t) = await Reported();
        PropertyView set = (await Set(h, me, t, "led", "on", "1")).Value!;
        Assert.Equal("true", set.Desired);                                     // in the property's own spelling
        Assert.Equal("false", set.Value);                                      // not done yet
        ReportAnswer still = (await h.Report(t.Token, new ReportedProperty("led", "on", "bool", "write", "", "false"))).Value!;
        Assert.Equal(new DesiredView("led", "on", "true"), Assert.Single(still.Desired));
        ReportAnswer done = (await h.Report(t.Token, new ReportedProperty("led", "on", "bool", "write", "", "true"))).Value!;
        Assert.Empty(done.Desired);
        Assert.Null((await h.Things.Property(t.Thing.Id, "led", "on"))!.Desired);
    }

    [Fact]
    public async Task A_wish_not_done_in_ten_minutes_is_forgotten()
    {
        (Harness h, Authed me, ThingWithToken t) = await Reported();
        Assert.True((await Set(h, me, t, "led", "on", "true")).Ok);
        h.Clock.Advance(ThingProperty.DesireLife + TimeSpan.FromSeconds(1));
        ReportAnswer r = (await h.Report(t.Token, new ReportedProperty("led", "on", "bool", "write", "", "false"))).Value!;
        Assert.Empty(r.Desired);
    }

    [Fact]
    public async Task Only_a_writable_property_is_set_and_only_with_a_value_of_its_type()
    {
        (Harness h, Authed me, ThingWithToken t) = await Reported();
        Assert.Equal(Errors.ReadOnly, (await Set(h, me, t, "bme280", "temperature", "30")).Error?.Code);
        Assert.Equal(Errors.BadValue, (await Set(h, me, t, "led", "on", "bright")).Error?.Code);
        Assert.Equal(Errors.BadValue, (await Set(h, me, t, "led", "on", null)).Error?.Code);
        Assert.Equal(Errors.NotFound, (await Set(h, me, t, "led", "colour", "red")).Error?.Code);
    }

    [Fact]
    public async Task A_wish_made_while_a_report_is_written_is_kept()
    {
        (Harness h, Authed me, ThingWithToken t) = await Reported();
        h.Things.WhileReporting = async () => Assert.True((await Set(h, me, t, "led", "on", "true")).Ok);

        Assert.True((await h.Report(t.Token, new ReportedProperty("led", "on", "bool", "write", "", "false"))).Ok);

        ThingProperty p = (await h.Things.Property(t.Thing.Id, "led", "on"))!;
        Assert.Equal(("true", "false"), (p.Desired, p.Value));                    // the report read no wish, and wrote none over it
    }

    [Fact]
    public async Task A_report_that_carries_out_a_wish_keeps_the_newer_one_made_meanwhile()
    {
        (Harness h, Authed me, ThingWithToken t) = await Reported();
        Assert.True((await Set(h, me, t, "led", "on", "true")).Ok);
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        h.Things.WhileReporting = async () => Assert.True((await Set(h, me, t, "led", "on", "false")).Ok);

        Assert.True((await h.Report(t.Token, new ReportedProperty("led", "on", "bool", "write", "", "true"))).Ok);

        ThingProperty p = (await h.Things.Property(t.Thing.Id, "led", "on"))!;
        Assert.Equal(("false", "true"), (p.Desired, p.Value));                    // "true" is done; the person's "false" waits
    }

    [Fact]
    public async Task A_property_the_board_turns_read_only_loses_its_wish()
    {
        (Harness h, Authed me, ThingWithToken t) = await Reported();
        Assert.True((await Set(h, me, t, "led", "on", "true")).Ok);
        ReportAnswer r = (await h.Report(t.Token, new ReportedProperty("led", "on", "bool", "read", "", "false"))).Value!;
        Assert.Empty(r.Desired);
    }
}

public class ThingStatsTests
{
    [Fact]
    public async Task The_admin_sees_how_many_things_are_there_and_online()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken a = await h.Enrol(me, "A");
        await h.Enrol(me, "B");
        await h.Report(a.Token, new ReportedProperty("bme280", "temperature", "float", "read", "C", "21.5"));
        (Authed admin, byte[] _) = await h.Admin();
        StatsView stats = (await new GetStats(h.A, h.ThingsOptions).Handle(admin, 30, h.Caller)).Value!;
        Assert.Equal(new ThingStats(2, 1, 1), stats.Things);
    }
}
