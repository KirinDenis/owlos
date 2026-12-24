using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>One-time links: only their hash. The hash is the key, so a link is found by it alone and its purpose checked here.</summary>
public sealed class EfTokens : ITokens
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfTokens(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task Add(OneTimeToken token)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.Tokens.Add(token);
        await db.SaveChangesAsync();
    }

    public async Task<OneTimeToken?> Find(byte[] hash, IReadOnlyCollection<TokenPurpose> purposes, DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await Live(db, hash, purposes, now);
    }

    /// <summary>The link, taken: of two uses at once only one deletes the row, and only that one gets it.</summary>
    public async Task<OneTimeToken?> Take(byte[] hash, IReadOnlyCollection<TokenPurpose> purposes, DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        OneTimeToken? token = await Live(db, hash, purposes, now);
        if (token is null)
        {
            return null;
        }

        int deleted = await db.Tokens.Where(t => t.Hash == hash).ExecuteDeleteAsync();
        return deleted == 1 ? token : null;
    }

    private static async Task<OneTimeToken?> Live(OwlosDb db, byte[] hash, IReadOnlyCollection<TokenPurpose> purposes, DateTimeOffset now)
    {
        OneTimeToken? token = await db.Tokens.AsNoTracking().FirstOrDefaultAsync(t => t.Hash == hash && t.Expires > now);
        if (token is null || !purposes.Contains(token.Purpose))
        {
            return null;
        }

        return token;
    }

    public async Task RemoveAllOf(Guid userId, TokenPurpose? purpose = null)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        IQueryable<OneTimeToken> tokens = db.Tokens.Where(t => t.UserId == userId);
        if (purpose is { } p)
        {
            tokens = tokens.Where(t => t.Purpose == p);
        }

        await tokens.ExecuteDeleteAsync();
    }

    public async Task<int> RemoveExpired(DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Tokens.Where(t => t.Expires <= now).ExecuteDeleteAsync();
    }
}
