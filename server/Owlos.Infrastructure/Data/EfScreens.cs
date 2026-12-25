using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>What each display shows: a row per display that was given a dashboard.</summary>
public sealed class EfScreens : IScreens
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfScreens(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task<int> Showing(Guid dashboardId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Screens.CountAsync(s => s.DashboardId == dashboardId);
    }

    public async Task<IReadOnlyList<Screen>> Of(Guid thingId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Screens.AsNoTracking().Where(s => s.ThingId == thingId).OrderBy(s => s.DeviceId).ToListAsync();
    }

    public async Task<Screen?> Get(Guid thingId, string deviceId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Screens.AsNoTracking().FirstOrDefaultAsync(s => s.ThingId == thingId && s.DeviceId == deviceId);
    }

    public async Task Save(Screen screen)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        bool there = await db.Screens.AnyAsync(s => s.ThingId == screen.ThingId && s.DeviceId == screen.DeviceId);
        if (there)
        {
            db.Screens.Update(screen);
        }
        else
        {
            db.Screens.Add(screen);
        }

        await db.SaveChangesAsync();
    }

    public async Task RemoveAllBut(Guid thingId, IReadOnlyList<string> deviceIds)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        List<string> keep = deviceIds.ToList();
        await db.Screens.Where(s => s.ThingId == thingId && !keep.Contains(s.DeviceId)).ExecuteDeleteAsync();
    }
}
