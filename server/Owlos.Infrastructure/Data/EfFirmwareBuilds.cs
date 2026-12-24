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
        await db.SaveChangesAsync();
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
