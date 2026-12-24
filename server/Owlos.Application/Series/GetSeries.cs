using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// GET /api/things/{id}/series?hours=24&amp;points=48[&amp;driver=x&amp;name=y]:
/// the numbers of my controller (bools as the share of the step they were
/// true) in even steps - its page's sparklines in one call, or one value's
/// graph over up to Things:KeepReadingsDays. The database counts the steps
/// (IReadings.Steps), so a long span costs no more than a short one.
/// </summary>
public sealed class GetSeries
{
    public const int MaxPoints = 1000;

    private readonly Accounts _accounts;
    private readonly IReadings _readings;
    private readonly ThingsOptions _options;

    public GetSeries(Accounts accounts, IReadings readings, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _readings = readings;
        _options = options.Value;
    }

    public Task<Result<IReadOnlyList<SeriesView>>> Handle(Authed me, Guid id, int hours, int points) => Handle(me, id, hours, points, null, null);

    /// <summary>Only that value when driver and name are given (both or neither); a value that is not there is "not found".</summary>
    public async Task<Result<IReadOnlyList<SeriesView>>> Handle(Authed me, Guid id, int hours, int points, string? driver, string? name)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        int maxHours = _options.KeepReadingsDays * 24;
        if (hours < 1 || hours > maxHours)
        {
            return Fails.BadRequest($"hours: 1 to {maxHours}.");
        }

        if (points < 2 || points > MaxPoints)
        {
            return Fails.BadRequest($"points: 2 to {MaxPoints}.");
        }

        bool one = !string.IsNullOrEmpty(driver) || !string.IsNullOrEmpty(name);
        if (one && (string.IsNullOrEmpty(driver) || string.IsNullOrEmpty(name)))
        {
            return Fails.BadRequest("driver and name: both, or neither.");
        }

        List<ThingProperty> numbers = (await _accounts.Things.Properties(t.Id))
            .Where(p => p.Type != PropertyType.Text && (!one || (p.Driver == driver && p.Name == name)))
            .OrderBy(p => p.Driver, StringComparer.Ordinal).ThenBy(p => p.Name, StringComparer.Ordinal)
            .ToList();
        if (one && numbers.Count == 0)
        {
            return new Error(Errors.NotFound, "The controller has no such number.");
        }

        DateTimeOffset now = _accounts.Now;
        DateTimeOffset from = now.AddHours(-hours);
        double step = (now - from).TotalSeconds / points;
        ILookup<string, ReadingStep> steps = (await _readings.Steps(t.Id, one ? driver : null, one ? name : null, from, step, points))
            .ToLookup(s => s.Driver + "." + s.Name);
        List<SeriesView> views = numbers
            .Select(p => new SeriesView(p.Driver, p.Name, PropertyValue.Of(p.Type), p.Unit, Points(steps[p.Driver + "." + p.Name], from, step)))
            .ToList();
        return Result<IReadOnlyList<SeriesView>>.Success(views);
    }

    /// <summary>The steps that have readings, oldest first, each at its middle (from + (i + 0.5) steps).</summary>
    private static IReadOnlyList<SeriesPoint> Points(IEnumerable<ReadingStep> steps, DateTimeOffset from, double stepSeconds) =>
        steps.OrderBy(s => s.Step)
            .Select(s => new SeriesPoint(from.AddSeconds((s.Step + 0.5) * stepSeconds), s.Avg, s.Min, s.Max, s.Count))
            .ToList();
}
