using Microsoft.EntityFrameworkCore;
using Owlos.Application;

namespace Owlos.Infrastructure.Data;

/// <summary>A "SELECT 1" with a short time limit: does the database answer now (GET /health).</summary>
public sealed class EfStoreHealth : IStoreHealth
{
    private readonly IDbContextFactory<OwlosDb> _factory;

    public EfStoreHealth(IDbContextFactory<OwlosDb> factory)
    {
        _factory = factory;
    }

    public async Task<string?> Problem()
    {
        try
        {
            using CancellationTokenSource limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await using OwlosDb db = await _factory.CreateDbContextAsync(limit.Token);
            await db.Database.ExecuteSqlRawAsync("SELECT 1", limit.Token);
            return null;
        }
        catch (Exception e) when (DatabaseProbe.IsUnreachable(e))
        {
            return e.Message;
        }
    }
}
