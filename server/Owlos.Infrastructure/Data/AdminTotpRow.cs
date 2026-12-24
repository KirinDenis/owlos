namespace Owlos.Infrastructure.Data;

/// <summary>admin_totp: an admin's authenticator secret, sealed (SealedAdminSecrets), and the last time step used.</summary>
public sealed class AdminTotpRow
{
    public Guid UserId { get; set; }
    public byte[] Secret { get; set; } = [];
    public long LastStep { get; set; }
    public DateTimeOffset Created { get; set; }
}
