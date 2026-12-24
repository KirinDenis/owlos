using Microsoft.EntityFrameworkCore;
using Owlos.Application;

namespace Owlos.Infrastructure.Data;

/// <summary>
/// The lockout's counts. A fail and a lock are each ONE statement (an upsert
/// in SQL, every value a parameter): two wrong passwords at once both count.
/// </summary>
public sealed class EfLoginLocks : ILoginLocks
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfLoginLocks(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task<DateTimeOffset?> LockedUntil(string key, DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        LoginLockRow? row = await db.LoginLocks.AsNoTracking().FirstOrDefaultAsync(l => l.Key == key && l.Until > now);
        return row?.Until;
    }

    public async Task<int> AddFail(string key, DateTimeOffset now, TimeSpan window)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        DateTimeOffset cut = now - window;
        List<int> fails = await db.Database.SqlQuery<int>($"""
            INSERT INTO login_locks (key, fails, since, until) VALUES ({key}, 1, {now}, NULL)
            ON CONFLICT (key) DO UPDATE SET
                fails = CASE WHEN login_locks.since < {cut} THEN 1 ELSE login_locks.fails + 1 END,
                since = CASE WHEN login_locks.since < {cut} THEN {now} ELSE login_locks.since END
            RETURNING fails AS "Value"
            """).ToListAsync();
        return fails[0];
    }

    public async Task Lock(string key, DateTimeOffset now, DateTimeOffset until)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO login_locks (key, fails, since, until) VALUES ({key}, 0, {now}, {until})
            ON CONFLICT (key) DO UPDATE SET fails = 0, since = {now}, until = {until}
            """);
    }

    public async Task Remove(string key)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.LoginLocks.Where(l => l.Key == key).ExecuteDeleteAsync();
    }

    public async Task<int> RemoveOld(DateTimeOffset now, TimeSpan window)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        DateTimeOffset cut = now - window;
        return await db.LoginLocks.Where(l => (l.Until == null || l.Until <= now) && l.Since < cut).ExecuteDeleteAsync();
    }
}
