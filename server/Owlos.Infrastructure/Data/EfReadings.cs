using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>The history of the numbers the things report (the graphs).</summary>
public sealed class EfReadings : IReadings
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfReadings(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task Add(IReadOnlyList<Reading> readings)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.Readings.AddRange(readings.Select(r => r with { Id = 0 }));
        await db.SaveChangesAsync();
    }

    /// <summary>The newest readings since then, at most limit of them, oldest first.</summary>
    public async Task<IReadOnlyList<Reading>> Since(Guid thingId, string driver, string name, DateTimeOffset since, int limit)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        List<Reading> newest = await db.Readings.AsNoTracking()
            .Where(r => r.ThingId == thingId && r.Driver == driver && r.Name == name && r.At >= since)
            .OrderByDescending(r => r.At)
            .Take(limit)
            .ToListAsync();
        newest.Reverse();
        return newest;
    }

    /// <summary>
    /// The steps counted by PostgreSQL in one GROUP BY over the index
    /// readings_property_at: the step of a reading is floor((at - from) / step),
    /// the last one also holding a reading a little later than now.
    /// </summary>
    public async Task<IReadOnlyList<ReadingStep>> Steps(Guid thingId, string? driver, string? name, DateTimeOffset from, double stepSeconds, int points)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        DateTimeOffset since = from.ToUniversalTime();
        int last = points - 1;
        List<ReadingStepRow> rows = driver is null || name is null
            ? await db.Database.SqlQuery<ReadingStepRow>($"""
                SELECT driver AS "Driver", name AS "Name",
                       LEAST(FLOOR(EXTRACT(EPOCH FROM (at - {since}))::double precision / {stepSeconds})::int, {last}) AS "Step",
                       AVG(value) AS "Avg", MIN(value) AS "Min", MAX(value) AS "Max", COUNT(*)::int AS "Count"
                FROM readings
                WHERE thing_id = {thingId} AND at >= {since}
                GROUP BY 1, 2, 3
                """).ToListAsync()
            : await db.Database.SqlQuery<ReadingStepRow>($"""
                SELECT driver AS "Driver", name AS "Name",
                       LEAST(FLOOR(EXTRACT(EPOCH FROM (at - {since}))::double precision / {stepSeconds})::int, {last}) AS "Step",
                       AVG(value) AS "Avg", MIN(value) AS "Min", MAX(value) AS "Max", COUNT(*)::int AS "Count"
                FROM readings
                WHERE thing_id = {thingId} AND driver = {driver} AND name = {name} AND at >= {since}
                GROUP BY 1, 2, 3
                """).ToListAsync();
        return rows.Select(r => new ReadingStep(r.Driver, r.Name, r.Step, r.Avg, r.Min, r.Max, r.Count)).ToList();
    }

    /// <summary>The readings one statement of the purge erases at most.</summary>
    public const int RemoveBatch = 10_000;

    /// <summary>
    /// In batches of RemoveBatch, each a statement of its own: a purge of
    /// months (a server off for long, Things:KeepReadingsDays made shorter)
    /// holds no lock for long and never meets the command's time limit.
    /// </summary>
    public async Task<int> RemoveBefore(DateTimeOffset cut)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        DateTimeOffset before = cut.ToUniversalTime();
        int total = 0;
        while (true)
        {
            int n = await db.Database.ExecuteSqlAsync($"""
                DELETE FROM readings WHERE id IN (SELECT id FROM readings WHERE at < {before} LIMIT {RemoveBatch})
                """);
            total += n;
            if (n < RemoveBatch)
            {
                return total;
            }
        }
    }
}
