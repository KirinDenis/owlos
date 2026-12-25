using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>The things and their properties (README.md 6). A thing deleted takes its properties and readings with it (the foreign keys cascade).</summary>
public sealed class EfThings : IThings
{
    /// <summary>The readings one statement deletes when a thing goes: a few seconds' work at most.</summary>
    public const int ReadingsAtOnce = 10_000;

    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfThings(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task Add(Thing thing)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.Things.Add(thing);
        await db.SaveChangesAsync();
    }

    public async Task<Thing?> ById(Guid id)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Things.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
    }

    public async Task<Thing?> ByTokenHash(byte[] tokenHash)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Things.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == tokenHash);
    }

    public async Task<IReadOnlyList<Thing>> ListOf(Guid ownerId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Things.AsNoTracking().Where(t => t.OwnerId == ownerId).OrderBy(t => t.Name).ThenBy(t => t.Created).ToListAsync();
    }

    public async Task<int> CountOf(Guid ownerId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Things.CountAsync(t => t.OwnerId == ownerId);
    }

    /// <summary>The person's columns only (IThings.Update): one statement, so a report at the same moment keeps what it wrote.</summary>
    public async Task Update(Thing thing)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.Things.Where(t => t.Id == thing.Id).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.Name, thing.Name)
            .SetProperty(t => t.Chip, thing.Chip)
            .SetProperty(t => t.Wiring, thing.Wiring)
            .SetProperty(t => t.WiringCrc, thing.WiringCrc));
    }

    public async Task Rekey(Thing thing)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.Things.Where(t => t.Id == thing.Id).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.TokenHash, thing.TokenHash)
            .SetProperty(t => t.KeyBox, thing.KeyBox)
            .SetProperty(t => t.HelloBoot, thing.HelloBoot)
            .SetProperty(t => t.HelloCount, thing.HelloCount));
    }

    public async Task SaveBoardSide(Thing thing)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        DateTimeOffset? seen = thing.LastSeen;
        await db.Things.Where(t => t.Id == thing.Id).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.Board, thing.Board)
            .SetProperty(t => t.Firmware, thing.Firmware)
            .SetProperty(t => t.Declared, thing.Declared)
            .SetProperty(t => t.DeclaredCrc, thing.DeclaredCrc)
            .SetProperty(t => t.BoardWiringCrc, thing.BoardWiringCrc)
            .SetProperty(t => t.LastSeen, t => t.LastSeen == null || t.LastSeen < seen ? seen : t.LastSeen));
    }

    public async Task SaveHello(Thing thing)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        DateTimeOffset? seen = thing.LastSeen;
        await db.Things.Where(t => t.Id == thing.Id).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.Chip, thing.Chip)
            .SetProperty(t => t.Firmware, thing.Firmware)
            .SetProperty(t => t.Board, thing.Board)
            .SetProperty(t => t.Mac, thing.Mac)
            .SetProperty(t => t.Signer, thing.Signer)
            .SetProperty(t => t.LastReset, thing.LastReset)
            .SetProperty(t => t.HelloBoot, thing.HelloBoot)
            .SetProperty(t => t.HelloCount, thing.HelloCount)
            .SetProperty(t => t.BoardWiringCrc, thing.BoardWiringCrc)
            .SetProperty(t => t.LastSeen, t => t.LastSeen == null || t.LastSeen < seen ? seen : t.LastSeen));
    }

    public async Task SaveLeft(Guid thingId, DateTimeOffset at)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.Things.Where(t => t.Id == thingId && (t.LeftAt == null || t.LeftAt < at)).ExecuteUpdateAsync(s => s.SetProperty(t => t.LeftAt, at));
    }

    public async Task RemoveProperties(Guid thingId, IReadOnlyList<ThingProperty> gone)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        foreach (ThingProperty p in gone)
        {
            await db.ThingProperties.Where(x => x.ThingId == thingId && x.Driver == p.Driver && x.Name == p.Name).ExecuteDeleteAsync();
        }
    }

    public async Task<IReadOnlyList<ThingProperty>> PropertiesOf(Guid ownerId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.ThingProperties.AsNoTracking()
            .Where(p => db.Things.Any(t => t.Id == p.ThingId && t.OwnerId == ownerId))
            .OrderBy(p => p.ThingId).ThenBy(p => p.Driver).ThenBy(p => p.Name)
            .ToListAsync();
    }

    public async Task Remove(Guid id)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await RemoveReadings(db, db.Readings.Where(r => r.ThingId == id));
        await db.Things.Where(t => t.Id == id).ExecuteDeleteAsync();
    }

    public async Task<int> RemoveAllOf(Guid ownerId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await RemoveReadings(db, db.Readings.Where(r => db.Things.Any(t => t.Id == r.ThingId && t.OwnerId == ownerId)));
        return await db.Things.Where(t => t.OwnerId == ownerId).ExecuteDeleteAsync();
    }

    /// <summary>
    /// A thing's readings go before it, ReadingsAtOnce in a statement: months of them in the one cascade of its delete would
    /// take longer than a command may.
    /// </summary>
    private static async Task RemoveReadings(OwlosDb db, IQueryable<Reading> readings)
    {
        while (await readings.OrderBy(r => r.Id).Take(ReadingsAtOnce).ExecuteDeleteAsync() > 0)
        {
            // the next ones
        }
    }

    public async Task<IReadOnlyList<ThingProperty>> Properties(Guid thingId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.ThingProperties.AsNoTracking().Where(p => p.ThingId == thingId).OrderBy(p => p.Driver).ThenBy(p => p.Name).ToListAsync();
    }

    public async Task<ThingProperty?> Property(Guid thingId, string driver, string name)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.ThingProperties.AsNoTracking().FirstOrDefaultAsync(p => p.ThingId == thingId && p.Driver == driver && p.Name == name);
    }

    /// <summary>
    /// The new properties added, and of the known ones the columns a report sets - in one save. Two first reports of a new property
    /// at once: the second finds it added, and writes over what the first said.
    /// </summary>
    public async Task SaveReported(Guid thingId, IReadOnlyList<ThingProperty> properties)
    {
        for (int attempt = 1; ; attempt++)
        {
            await using OwlosDb db = await _factory.CreateDbContextAsync();
            List<string> known = await db.ThingProperties.Where(p => p.ThingId == thingId).Select(p => p.Driver + "." + p.Name).ToListAsync();
            HashSet<string> there = new HashSet<string>(known);
            foreach (ThingProperty p in properties)
            {
                if (there.Contains(p.Driver + "." + p.Name))
                {
                    EntityEntry<ThingProperty> e = db.ThingProperties.Attach(p);
                    e.Property(x => x.Type).IsModified = true;
                    e.Property(x => x.Access).IsModified = true;
                    e.Property(x => x.Unit).IsModified = true;
                    e.Property(x => x.Value).IsModified = true;
                    e.Property(x => x.ReportedAt).IsModified = true;
                    e.Property(x => x.ReadingAt).IsModified = true;
                }
                else
                {
                    db.ThingProperties.Add(p);
                }
            }

            try
            {
                await db.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException e) when (attempt == 1 && DbErrors.IsUniqueViolation(e))
            {
                // another report added one of the new ones just now: again, with it known
            }
        }
    }

    public async Task Desire(Guid thingId, string driver, string name, string desired, DateTimeOffset at)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.ThingProperties.Where(p => p.ThingId == thingId && p.Driver == driver && p.Name == name)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Desired, desired).SetProperty(p => p.DesiredAt, at));
    }

    public async Task WishDone(Guid thingId, string driver, string name, DateTimeOffset madeAt)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.ThingProperties.Where(p => p.ThingId == thingId && p.Driver == driver && p.Name == name && p.DesiredAt == madeAt)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Desired, (string?)null).SetProperty(p => p.DesiredAt, (DateTimeOffset?)null));
    }

    public async Task<ThingStats> Stats(DateTimeOffset now, TimeSpan online)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        DateTimeOffset since = now - online;
        int total = await db.Things.CountAsync();
        // As Thing.IsOnline: heard within the window, and its link has not ended since.
        int live = await db.Things.CountAsync(t => t.LastSeen > since && (t.LeftAt == null || t.LeftAt < t.LastSeen));
        int properties = await db.ThingProperties.CountAsync();
        return new ThingStats(total, live, properties);
    }
}
