using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Tests;

// GET /api/things/{id}/series (GetSeries): every number of a controller in even
// steps - average, lowest, highest; a step with no reading has no point.

public class SeriesTests
{
    [Fact]
    public async Task Each_number_comes_in_even_steps_and_a_step_without_readings_is_a_gap()
    {
        (Harness h, Authed me, ThingWithToken t) = await Ready();
        DateTimeOffset start = h.Clock.UtcNow;
        // The report makes the properties (and a reading of 21 at the start); the text state has no series.
        Assert.True((await h.Report(t.Token, Number("temperature", "21"), State())).Ok);
        await h.Readings.Add(new[]
        {
            new Reading(0, t.Thing.Id, "bme280", "temperature", start.AddMinutes(5), 22),
            new Reading(0, t.Thing.Id, "bme280", "temperature", start.AddMinutes(35), 25),
        });
        h.Clock.Advance(TimeSpan.FromHours(1));

        SeriesView temperature = Assert.Single((await Series(h).Handle(me, t.Thing.Id, 1, 4)).Value!);
        Assert.Equal("float", temperature.Type);
        Assert.Equal("C", temperature.Unit);
        Assert.Equal(2, temperature.Points.Count);                               // nothing in the second and the fourth quarter
        SeriesPoint first = temperature.Points[0];
        Assert.Equal(start.AddMinutes(7.5), first.At);                           // the middle of its step
        Assert.Equal(21.5, first.Avg);
        Assert.Equal(21, first.Min);
        Assert.Equal(22, first.Max);
        Assert.Equal(2, first.Count);
        Assert.Equal(25, temperature.Points[1].Avg);
    }

    [Fact]
    public async Task A_switch_is_the_share_of_its_step_it_was_on()
    {
        (Harness h, Authed me, ThingWithToken t) = await Ready();
        DateTimeOffset start = h.Clock.UtcNow;
        Assert.True((await h.Report(t.Token, new ReportedProperty("led", "on", "bool", "write", "", "true"))).Ok);
        await h.Readings.Add(new[]
        {
            new Reading(0, t.Thing.Id, "led", "on", start.AddMinutes(10), 0),
            new Reading(0, t.Thing.Id, "led", "on", start.AddMinutes(20), 1),
            new Reading(0, t.Thing.Id, "led", "on", start.AddMinutes(25), 1),
        });
        h.Clock.Advance(TimeSpan.FromHours(1));

        SeriesView led = Assert.Single((await Series(h).Handle(me, t.Thing.Id, 1, 2)).Value!);
        Assert.Equal("bool", led.Type);
        Assert.Equal(0.75, led.Points[0].Avg);                                   // on at 0, 20 and 25 minutes; off at 10
    }

    [Fact]
    public async Task Hours_and_points_are_checked_and_another_persons_controller_is_not_found()
    {
        (Harness h, Authed me, ThingWithToken t) = await Ready();
        (User _, string otherToken) = await h.Person("other@example.com");
        Authed other = await h.Authed(otherToken);
        GetSeries series = Series(h);
        Assert.Equal(Errors.NotFound, (await series.Handle(other, t.Thing.Id, 24, 48)).Error?.Code);
        Assert.Equal(Errors.BadRequest, (await series.Handle(me, t.Thing.Id, 0, 48)).Error?.Code);
        Assert.Equal(Errors.BadRequest, (await series.Handle(me, t.Thing.Id, 24, 1)).Error?.Code);
        Assert.Equal(Errors.BadRequest, (await series.Handle(me, t.Thing.Id, 24, GetSeries.MaxPoints + 1)).Error?.Code);
    }

    [Fact]
    public async Task One_value_comes_alone_when_its_driver_and_name_are_given()
    {
        (Harness h, Authed me, ThingWithToken t) = await Ready();
        Assert.True((await h.Report(t.Token, Number("temperature", "21"), Number("humidity", "40"))).Ok);
        h.Clock.Advance(TimeSpan.FromMinutes(30));
        GetSeries series = Series(h);

        SeriesView humidity = Assert.Single((await series.Handle(me, t.Thing.Id, 1, 4, "bme280", "humidity")).Value!);
        Assert.Equal("humidity", humidity.Name);
        Assert.Equal(40, Assert.Single(humidity.Points).Avg);
        Assert.Equal(2, (await series.Handle(me, t.Thing.Id, 1, 4)).Value!.Count);
        Assert.Equal(Errors.NotFound, (await series.Handle(me, t.Thing.Id, 1, 4, "bme280", "pressure")).Error?.Code);
        Assert.Equal(Errors.BadRequest, (await series.Handle(me, t.Thing.Id, 1, 4, "bme280", null)).Error?.Code);
    }

    [Fact]
    public async Task A_reading_a_little_after_now_counts_in_the_last_step()
    {
        (Harness h, Authed me, ThingWithToken t) = await Ready();
        DateTimeOffset start = h.Clock.UtcNow;
        Assert.True((await h.Report(t.Token, Number("temperature", "21"))).Ok);
        h.Clock.Advance(TimeSpan.FromHours(1));
        await h.Readings.Add(new[] { new Reading(0, t.Thing.Id, "bme280", "temperature", h.Clock.UtcNow.AddSeconds(5), 30) });

        SeriesView temperature = Assert.Single((await Series(h).Handle(me, t.Thing.Id, 1, 4)).Value!);
        Assert.Equal(start.AddMinutes(52.5), temperature.Points[^1].At);         // the fourth quarter's middle
        Assert.Equal(30, temperature.Points[^1].Avg);
    }

    private static GetSeries Series(Harness h) => new(h.A, h.Readings, h.ThingsOptions);

    private static ReportedProperty Number(string name, string value) => new("bme280", name, "float", "read", "C", value);

    private static ReportedProperty State() => new("bme280", "state", "text", "read", "", "ok");

    private static async Task<(Harness H, Authed Me, ThingWithToken T)> Ready()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        return (h, me, await h.Enrol(me));
    }
}
