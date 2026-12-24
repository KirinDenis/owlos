using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Owlos.Infrastructure.Data;

/// <summary>What a failed save means, for the stores that answer "taken" instead of throwing.</summary>
internal static class DbErrors
{
    /// <summary>A unique index refused the row (an e-mail key, a token hash that is already there).</summary>
    public static bool IsUniqueViolation(DbUpdateException e) =>
        e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
