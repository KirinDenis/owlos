namespace Owlos.Infrastructure.Data;

/// <summary>
/// identities: another way into the same account (Google later). Empty for
/// now. No domain type: only the users' store reads it.
/// </summary>
public sealed class IdentityRow
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Provider { get; set; } = "";
    public string Subject { get; set; } = "";
    public DateTimeOffset Created { get; set; }
}
