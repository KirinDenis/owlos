using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>Signed-in browsers: only the SHA-256 of each cookie's token.</summary>
public sealed class EfSessions : ISessions
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfSessions(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task Add(Session session)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
    }

    public async Task<Session?> ByTokenHash(byte[] tokenHash)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.TokenHash == tokenHash);
    }

    public async Task<Session?> ById(Guid id)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
    }

    /// <summary>Only what a use changes: when it was last used and when it expires.</summary>
    public async Task Update(Session session)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.Sessions.Where(s => s.Id == session.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastUsed, session.LastUsed).SetProperty(s => s.Expires, session.Expires));
    }

    public async Task Remove(Guid id)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.Sessions.Where(s => s.Id == id).ExecuteDeleteAsync();
    }

    public async Task<int> RemoveAllOf(Guid userId, Guid? except = null, SessionKind? kind = null)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        IQueryable<Session> sessions = db.Sessions.Where(s => s.UserId == userId);
        if (except is { } keep)
        {
            sessions = sessions.Where(s => s.Id != keep);
        }

        if (kind is { } k)
        {
            sessions = sessions.Where(s => s.Kind == k);
        }

        return await sessions.ExecuteDeleteAsync();
    }

    public async Task<IReadOnlyList<Session>> ListOf(Guid userId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Sessions.AsNoTracking().Where(s => s.UserId == userId).OrderByDescending(s => s.LastUsed).ToListAsync();
    }

    public async Task<IReadOnlyList<Session>> LiveOfKind(SessionKind kind, DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        DateTimeOffset idle = now - Session.AdminIdle;
        return await db.Sessions.AsNoTracking()
            .Where(s => s.Kind == kind && s.Expires > now && (s.Kind != SessionKind.Admin || s.LastUsed > idle))
            .OrderByDescending(s => s.LastUsed)
            .ToListAsync();
    }

    public async Task<int> RemoveExpired(DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        DateTimeOffset idle = now - Session.AdminIdle;
        return await db.Sessions.Where(s => s.Expires <= now || (s.Kind == SessionKind.Admin && s.LastUsed <= idle)).ExecuteDeleteAsync();
    }
}
