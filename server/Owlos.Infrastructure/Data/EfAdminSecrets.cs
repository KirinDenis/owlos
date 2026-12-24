using Microsoft.EntityFrameworkCore;
using Owlos.Application;

namespace Owlos.Infrastructure.Data;

/// <summary>
/// The admins' authenticator secrets as the table keeps them - sealed
/// already: SealedAdminSecrets wraps this store and does the sealing.
/// </summary>
public sealed class EfAdminSecrets : IAdminSecrets
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfAdminSecrets(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task<(byte[] Secret, long LastStep)?> Get(Guid userId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        AdminTotpRow? row = await db.AdminTotp.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId);
        if (row is null)
        {
            return null;
        }

        return (row.Secret, row.LastStep);
    }

    /// <summary>A new secret: no step of it used yet.</summary>
    public async Task Set(Guid userId, byte[] secret, DateTimeOffset now)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        AdminTotpRow? row = await db.AdminTotp.FirstOrDefaultAsync(a => a.UserId == userId);
        if (row is null)
        {
            db.AdminTotp.Add(new AdminTotpRow { UserId = userId, Secret = secret, LastStep = 0, Created = now });
        }
        else
        {
            row.Secret = secret;
            row.LastStep = 0;
            row.Created = now;
        }

        await db.SaveChangesAsync();
    }

    /// <summary>Whether this time step is used now for the first time: a code works once (two at once: one wins).</summary>
    public async Task<bool> Use(Guid userId, long step)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        int used = await db.AdminTotp.Where(a => a.UserId == userId && a.LastStep < step)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.LastStep, step));
        return used == 1;
    }

    public async Task Remove(Guid userId)
    {
        await using OwlosDb db = await _factory.CreateDbContextAsync();
        await db.AdminTotp.Where(a => a.UserId == userId).ExecuteDeleteAsync();
    }
}
