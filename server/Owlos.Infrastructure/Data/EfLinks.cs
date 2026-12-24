using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>The controllers' links (docs/ARCHITECTURE.md 5): a row each time a controller was online.</summary>
public sealed class EfLinks : ILinks
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfLinks(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task Add(ThingLink link)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.Links.Add(link);
        await db.SaveChangesAsync();
    }

    public async Task<bool> Update(ThingLink link)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        int changed = await db.Links.Where(l => l.Id == link.Id && l.Ended == null).ExecuteUpdateAsync(s => s
            .SetProperty(l => l.LastHeard, link.LastHeard)
            .SetProperty(l => l.Ended, link.Ended)
            .SetProperty(l => l.EndReason, link.EndReason)
            .SetProperty(l => l.Ssid, link.Ssid)
            .SetProperty(l => l.Bssid, link.Bssid)
            .SetProperty(l => l.Channel, link.Channel)
            .SetProperty(l => l.Ip, link.Ip)
            .SetProperty(l => l.Rssi, link.Rssi)
            .SetProperty(l => l.Packets, link.Packets)
            .SetProperty(l => l.Retries, link.Retries));
        return changed > 0;
    }

    public async Task<ThingLink?> OpenOf(Guid thingId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Links.AsNoTracking().Where(l => l.ThingId == thingId && l.Ended == null).OrderByDescending(l => l.Began).FirstOrDefaultAsync();
    }

    public async Task<IReadOnlyList<ThingLink>> Since(Guid thingId, DateTimeOffset since, int limit)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Links.AsNoTracking()
            .Where(l => l.ThingId == thingId && (l.Ended == null || l.Ended > since))
            .OrderByDescending(l => l.Began)
            .Take(limit)
            .ToListAsync();
    }

    public async Task<int> EndAllOpen(string reason)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Links.Where(l => l.Ended == null).ExecuteUpdateAsync(s => s
            .SetProperty(l => l.Ended, l => l.LastHeard)
            .SetProperty(l => l.EndReason, reason));
    }

    public async Task<int> RemoveBefore(DateTimeOffset cut)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Links.Where(l => l.Ended != null && l.Ended < cut).ExecuteDeleteAsync();
    }
}
