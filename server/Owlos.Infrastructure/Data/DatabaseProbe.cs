using Npgsql;

namespace Owlos.Infrastructure.Data;

/// <summary>Where the database is (never with its password), and whether it answers at all - before EF is asked anything.</summary>
public static class DatabaseProbe
{
    /// <summary>"PostgreSQL host:port/database" - for the start report and the rig.</summary>
    public static string Describe(string connectionString)
    {
        NpgsqlConnectionStringBuilder b = new NpgsqlConnectionStringBuilder(connectionString);
        return $"PostgreSQL {b.Host}:{b.Port}/{b.Database}";
    }

    /// <summary>Null when a short connect works now; otherwise why not.</summary>
    public static async Task<string?> Problem(string connectionString)
    {
        try
        {
            NpgsqlConnectionStringBuilder b = new NpgsqlConnectionStringBuilder(connectionString) { Timeout = 3 };
            await using NpgsqlConnection c = new NpgsqlConnection(b.ConnectionString);
            await c.OpenAsync();
            return null;
        }
        catch (Exception e) when (IsUnreachable(e) || e is ArgumentException)
        {
            return e.Message;
        }
    }

    /// <summary>The failures that mean "the database is not there now", not a bug.</summary>
    public static bool IsUnreachable(Exception e) =>
        e is NpgsqlException or OperationCanceledException or System.Net.Sockets.SocketException or TimeoutException
        || e.InnerException is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException;
}
