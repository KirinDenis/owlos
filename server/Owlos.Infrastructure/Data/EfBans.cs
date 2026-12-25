using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>Blocks of addresses and accounts. An ended block stays for Guard:MemoryDays: the next block of the same target is longer.</summary>
public sealed class EfBans : IBans
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfBans(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task Add(Ban ban)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.Bans.Add(ban);
        await db.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<Ban>> Active(DateTimeOffset now, BanKind? kind = null)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        IQueryable<Ban> bans = db.Bans.AsNoTracking().Where(b => b.Lifted == null && (b.Until == null || b.Until > now));
        if (kind is { } k)
        {
            bans = bans.Where(b => b.Kind == k);
        }

        return await bans.OrderByDescending(b => b.Created).ToListAsync();
    }

    public async Task<int> CountSince(BanKind kind, string target, DateTimeOffset since)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Bans.CountAsync(b => b.Kind == kind && b.Target == target && b.Created >= since);
    }

    /// <summary>The block, lifted now; null when there is none or it was lifted already (of two lifts at once, one wins).</summary>
    public async Task<Ban?> Lift(Guid id, DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        int lifted = await db.Bans.Where(b => b.Id == id && b.Lifted == null).ExecuteUpdateAsync(set => set.SetProperty(b => b.Lifted, now));
        if (lifted != 1)
        {
            return null;
        }

        return await db.Bans.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id);
    }

    public async Task<int> RemoveEnded(DateTimeOffset cut, DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Bans.Where(b => b.Created < cut && (b.Lifted != null || (b.Until != null && b.Until <= now))).ExecuteDeleteAsync();
    }

    public async Task<int> LiftAllOf(BanKind kind, string target, DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Bans.Where(b => b.Kind == kind && b.Target == target && b.Lifted == null)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.Lifted, now));
    }
}
