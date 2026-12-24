using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Infrastructure.Data;

namespace Owlos.Infrastructure;

/// <summary>
/// At start, before anything else: the database must answer - a server that
/// is set to a database and cannot reach it does not start - and then gets
/// its EF migrations (Data\Migrations). EF takes a lock in the database while
/// it migrates, so two servers starting at once wait for each other.
/// </summary>
public sealed class DatabaseStartup : IHostedService
{
    private readonly IDbContextFactory<OwlosDb> _factory;
    private readonly string _connection;
    private readonly ILogger<DatabaseStartup> _log;

    public DatabaseStartup(IDbContextFactory<OwlosDb> factory, IOptions<DbOptions> options, ILogger<DatabaseStartup> log)
    {
        _factory = factory;
        _connection = options.Value.Connection;
        _log = log;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        string? problem = await DatabaseProbe.Problem(_connection);
        if (problem is not null)
        {
            throw new StartRefusedException($"the database does not answer ({problem}). Start PostgreSQL (development: DB.BAT start) and start again.");
        }

        await using OwlosDb db = await _factory.CreateDbContextAsync(cancellationToken);
        List<string> pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        await db.Database.MigrateAsync(cancellationToken);
        _log.LogInformation("database {Where}: {Migrations}", DatabaseProbe.Describe(_connection),
                            pending.Count > 0 ? "migrations applied now: " + string.Join(", ", pending) : "schema up to date");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
