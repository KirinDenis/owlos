using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>Who did what, when, from where; the addresses erased after Privacy:KeepDays (README.md 3).</summary>
public sealed class EfActivity : IActivity
{
    public const int MaxDetailLength = 500;

    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfActivity(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task Add(ActivityEvent e)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        string? detail = e.Detail is { Length: > MaxDetailLength } d ? d[..MaxDetailLength] : e.Detail;
        db.Activity.Add(e with { Id = 0, Detail = detail });
        await db.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<ActivityEvent>> ListOf(Guid userId, int limit)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Activity.AsNoTracking().Where(a => a.UserId == userId)
            .OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Take(limit).ToListAsync();
    }

    public async Task Anonymise(Guid userId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.Activity.Where(a => a.UserId == userId).ExecuteUpdateAsync(set => set
            .SetProperty(a => a.UserId, (Guid?)null)
            .SetProperty(a => a.Address, (string?)null)
            .SetProperty(a => a.Detail, (string?)null));
    }

    /// <summary>The addresses older than the cut, out of the activity and the sessions.</summary>
    public async Task<int> EraseAddressesBefore(DateTimeOffset cut)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        int erased = await db.Activity.Where(a => a.Address != null && a.At < cut)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Address, (string?)null));
        await db.Sessions.Where(s => s.Address != null && s.Created < cut)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.Address, (string?)null));
        return erased;
    }

    public async Task<int> RemoveBefore(DateTimeOffset cut)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Activity.Where(a => a.At < cut).ExecuteDeleteAsync();
    }

    /// <summary>How many of one kind each day (UTC) since then - the admin's graphs; counted here from the times alone.</summary>
    public async Task<IReadOnlyList<DayCount>> PerDay(string kind, DateTimeOffset since)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        List<DateTimeOffset> times = await db.Activity.AsNoTracking().Where(a => a.Kind == kind && a.At >= since).Select(a => a.At).ToListAsync();
        return times
            .GroupBy(t => DateOnly.FromDateTime(t.UtcDateTime))
            .OrderBy(g => g.Key)
            .Select(g => new DayCount(g.Key, g.Count()))
            .ToList();
    }

    public async Task<IReadOnlyList<ActivityEvent>> AdminSignIns(int limit)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Activity.AsNoTracking()
            .Where(a => a.Kind == Activity.AdminLogin || (a.Kind == Activity.LoginFailed && (a.Detail == "admin" || a.Detail == "totp")))
            .OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Take(limit).ToListAsync();
    }
}
