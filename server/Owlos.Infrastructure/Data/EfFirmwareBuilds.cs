using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>The firmware the server built: a row per build, who built what (docs/ARCHITECTURE.md 11.5).</summary>
public sealed class EfFirmwareBuilds : IFirmwareBuilds
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfFirmwareBuilds(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task Add(FirmwareBuild build)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.FirmwareBuilds.Add(build);
        await db.SaveChangesAsync();
    }

    public async Task Save(FirmwareBuild build)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.FirmwareBuilds.Update(build);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // its row is gone: its account was deleted while it was built
        }
    }

    public async Task<FirmwareBuild?> ById(Guid id)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.FirmwareBuilds.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id);
    }

    public async Task<IReadOnlyList<FirmwareBuild>> Of(Guid thingId, int limit)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.FirmwareBuilds.AsNoTracking().Where(b => b.ThingId == thingId).OrderByDescending(b => b.Created).Take(limit).ToListAsync();
    }

    public async Task<IReadOnlySet<string>> KeysInUse(DateTimeOffset since, IReadOnlyCollection<Guid> builds)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        List<Guid> ids = builds.ToList();
        List<string> keys = await db.FirmwareBuilds.AsNoTracking()
            .Where(b => b.Created >= since || b.State == BuildState.Queued || b.State == BuildState.Running || ids.Contains(b.Id))
            .Select(b => b.Key)
            .Distinct()
            .ToListAsync();
        return keys.ToHashSet();
    }

    public async Task<IReadOnlyList<FirmwareBuild>> OfOwner(Guid ownerId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.FirmwareBuilds.AsNoTracking().Where(b => b.OwnerId == ownerId).OrderByDescending(b => b.Created).ToListAsync();
    }

    public async Task RemoveAllOf(Guid ownerId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.FirmwareBuilds.Where(b => b.OwnerId == ownerId).ExecuteDeleteAsync();
    }

    public async Task<IReadOnlySet<string>> KeysNamed(IReadOnlyCollection<string> keys)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        List<string> asked = keys.ToList();
        List<string> named = await db.FirmwareBuilds.AsNoTracking().Where(b => asked.Contains(b.Key)).Select(b => b.Key).Distinct().ToListAsync();
        return named.ToHashSet();
    }

    public async Task<IReadOnlyList<FirmwareBuild>> Unfinished()
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.FirmwareBuilds.AsNoTracking()
            .Where(b => b.State == BuildState.Queued || b.State == BuildState.Running)
            .OrderBy(b => b.Created)
            .ToListAsync();
    }

    public async Task<int> CountSince(Guid ownerId, DateTimeOffset since)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.FirmwareBuilds.CountAsync(b => b.OwnerId == ownerId && b.Created >= since && !b.Cached);
    }
}
