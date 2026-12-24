using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Owlos.Infrastructure.Data;

/// <summary>
/// For `dotnet ef migrations add` only (README.md): the tools make the model
/// from this, with no server and no database. The connection here is never
/// opened - a migration is made from the model alone.
/// </summary>
public sealed class OwlosDbDesignFactory : IDesignTimeDbContextFactory<OwlosDb>
{
    public OwlosDb CreateDbContext(string[] args)
    {
        DbContextOptions<OwlosDb> options = new DbContextOptionsBuilder<OwlosDb>()
            .UseNpgsql("Host=localhost;Database=owlos_design")
            .Options;
        return new OwlosDb(options);
    }
}
