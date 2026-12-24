namespace Owlos.Infrastructure.Data;

/// <summary>login_locks: the lockout's count of one key ("login:" + the e-mail key in hex - no address).</summary>
public sealed class LoginLockRow
{
    public string Key { get; set; } = "";
    public int Fails { get; set; }
    /// <summary>The first fail counted now.</summary>
    public DateTimeOffset Since { get; set; }
    /// <summary>Locked until then; null: not locked.</summary>
    public DateTimeOffset? Until { get; set; }
}
