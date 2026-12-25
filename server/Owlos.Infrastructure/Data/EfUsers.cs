using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>The accounts. No address anywhere: only its key (README.md 2).</summary>
public sealed class EfUsers : IUsers
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfUsers(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task<User?> ById(Guid id)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
    }

    public async Task<User?> ByEmailKey(byte[] emailKey)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.EmailKey == emailKey);
    }

    public async Task<bool> Add(User user)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.Users.Add(user);
        return await SaveUnlessTaken(db);
    }

    public async Task<bool> Update(User user)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        db.Users.Update(user);
        return await SaveUnlessTaken(db);
    }

    public async Task MarkSeen(Guid id, DateTimeOffset at)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.Users.Where(u => u.Id == id && u.State != UserState.Deleted && (u.LastSeen == null || u.LastSeen < at))
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastSeen, at));
    }

    public async Task<bool> ChangePasswordHash(Guid id, string was, string hash)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        int changed = await db.Users.Where(u => u.Id == id && u.PasswordHash == was)
                              .ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, hash));
        return changed == 1;
    }

    /// <summary>False when the e-mail key belongs to another account already.</summary>
    private static async Task<bool> SaveUnlessTaken(OwlosDb db)
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e))
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<User>> Search(UserQuery query, DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        IQueryable<User> users = db.Users.AsNoTracking().Where(u => u.State != UserState.Deleted);
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            string text = query.Text.Trim().ToLowerInvariant();
            users = users.Where(u => u.Name.ToLower().Contains(text));
        }

        if (query.EmailKey is { } key)
        {
            users = users.Where(u => u.EmailKey == key);
        }

        if (query.State is { } state)
        {
            users = users.Where(u => u.State == state);
        }

        if (query.Verified is { } verified)
        {
            users = users.Where(u => u.EmailVerified == verified);
        }

        if (query.ActiveDays is { } days)
        {
            DateTimeOffset since = now.AddDays(-days);
            users = users.Where(u => u.LastSeen >= since);
        }

        return await users.OrderByDescending(u => u.Created).Skip(query.Offset).Take(query.Limit).ToListAsync();
    }

    public async Task<UserStats> Stats(DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        DateTimeOffset day = now.AddDays(-1);
        DateTimeOffset week = now.AddDays(-7);
        DateTimeOffset month = now.AddDays(-30);
        IQueryable<User> kept = db.Users.Where(u => u.State != UserState.Deleted);
        IQueryable<User> active = db.Users.Where(u => u.State == UserState.Active);
        int total = await kept.CountAsync();
        int verified = await kept.CountAsync(u => u.EmailVerified);
        int active1 = await active.CountAsync(u => u.LastSeen >= day);
        int active7 = await active.CountAsync(u => u.LastSeen >= week);
        int active30 = await active.CountAsync(u => u.LastSeen >= month);
        int blocked = await db.Users.CountAsync(u => u.State == UserState.Blocked);
        int admins = await active.CountAsync(u => u.Role == Role.Admin);
        return new UserStats(total, verified, active1, active7, active30, blocked, admins);
    }

    public async Task<IReadOnlyList<User>> Unverified(DateTimeOffset before, int limit)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        return await db.Users.AsNoTracking()
            .Where(u => u.State == UserState.Active && !u.EmailVerified && u.Created < before)
            .OrderBy(u => u.Created)
            .Take(limit)
            .ToListAsync();
    }

    public async Task RemoveIdentities(Guid userId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.Identities.Where(i => i.UserId == userId).ExecuteDeleteAsync();
    }
}
