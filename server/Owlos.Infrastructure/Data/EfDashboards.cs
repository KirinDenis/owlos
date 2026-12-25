using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>The people's dashboards; a dashboard deleted leaves the screens that showed it on the clock (the key sets null).</summary>
public sealed class EfDashboards : IDashboards
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfDashboards(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task Add(Dashboard dashboard)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.Dashboards.Add(dashboard);
        await db.SaveChangesAsync();
    }

    public async Task<Dashboard?> ById(Guid id)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Dashboards.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
    }

    public async Task<IReadOnlyList<Dashboard>> ListOf(Guid ownerId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Dashboards.AsNoTracking().Where(d => d.OwnerId == ownerId).OrderBy(d => d.Name).ThenBy(d => d.Created).ToListAsync();
    }

    public async Task<int> CountOf(Guid ownerId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Dashboards.CountAsync(d => d.OwnerId == ownerId);
    }

    public async Task Update(Dashboard dashboard)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.Dashboards.Update(dashboard);
        await db.SaveChangesAsync();
    }

    public async Task Remove(Guid id)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.Dashboards.Where(d => d.Id == id).ExecuteDeleteAsync();
    }

    public async Task RemoveAllOf(Guid ownerId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.Dashboards.Where(d => d.OwnerId == ownerId).ExecuteDeleteAsync();
    }
}
