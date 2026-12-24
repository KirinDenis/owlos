namespace Owlos.Domain;

public enum Role { User, Admin }

public enum UserState { Active, Blocked, Deleted }

/// <summary>
/// A person's account (README.md 1). Nothing here depends on how they sign in:
/// a password today, Google later (an identity row linked to the same user).
/// State changes go through the methods, which keep the rules.
/// </summary>
public sealed class User
{
    /// <summary>last_seen is written at most once a minute (README.md 3, privacy and load).</summary>
    public static readonly TimeSpan SeenEvery = TimeSpan.FromMinutes(1);

    /// <summary>The display name when a person gives none - never a part of their address (README.md 2: no address is kept).</summary>
    public const string DefaultName = "Owner";

    public Guid Id { get; }
    /// <summary>
    /// HMAC-SHA256(pepper, lower(trim(email))) - the only trace of the address
    /// (README.md 2). The address itself is never kept; a deleted account has no key.
    /// </summary>
    public byte[]? EmailKey { get; private set; }
    public bool EmailVerified { get; private set; }
    public string Name { get; private set; }
    public string? PasswordHash { get; private set; }
    public Role Role { get; private set; }
    public UserState State { get; private set; }
    public string? BlockReason { get; private set; }
    public DateTimeOffset Created { get; }
    public DateTimeOffset? LastSeen { get; private set; }

    public User(Guid id, byte[]? emailKey, bool emailVerified, string name, string? passwordHash, Role role,
                UserState state, string? blockReason, DateTimeOffset created, DateTimeOffset? lastSeen)
    {
        Id = id; EmailKey = emailKey; EmailVerified = emailVerified; Name = name; PasswordHash = passwordHash;
        Role = role; State = state; BlockReason = blockReason; Created = created; LastSeen = lastSeen;
    }

    public static User Register(Guid id, byte[] emailKey, string name, string passwordHash, DateTimeOffset now) =>
        new(id, emailKey, false, name, passwordHash, Role.User, UserState.Active, null, now, null);

    /// <summary>Whether this key is the account's (the address the person typed, hashed).</summary>
    public bool HasEmailKey(ReadOnlySpan<byte> key) => EmailKey is { } k && k.AsSpan().SequenceEqual(key);

    public bool IsActive => State == UserState.Active;

    /// <summary>Until the e-mail is verified a person can sign in and look around - not enrol a thing.</summary>
    public bool CanEnrol => IsActive && EmailVerified;

    public void MarkVerified() => EmailVerified = true;

    /// <summary>A new address, proven by a link sent to it - so it is verified at once.</summary>
    public void ChangeEmail(byte[] emailKey)
    {
        EmailKey = emailKey;
        EmailVerified = true;
    }

    public void SetPassword(string hash) => PasswordHash = hash;

    public void Rename(string name) => Name = name;

    public void MakeAdmin() => Role = Role.Admin;

    public void MakeUser() => Role = Role.User;

    public bool Block(string reason)
    {
        if (State != UserState.Active)
        {
            return false;
        }

        State = UserState.Blocked;
        BlockReason = reason;
        return true;
    }

    public bool Unblock()
    {
        if (State != UserState.Blocked)
        {
            return false;
        }

        State = UserState.Active;
        BlockReason = null;
        return true;
    }

    /// <summary>Deleted (GDPR): the personal data wiped; only the id stays, so the anonymised activity still adds up.</summary>
    public void Delete()
    {
        State = UserState.Deleted;
        EmailKey = null;
        EmailVerified = false;
        Name = "";
        PasswordHash = null;
        Role = Role.User;
        BlockReason = null;
        LastSeen = null;
    }

    /// <summary>Seen now; true when it is time to write it down.</summary>
    public bool Seen(DateTimeOffset now)
    {
        if (LastSeen is { } last && now - last < SeenEvery)
        {
            return false;
        }

        LastSeen = now;
        return true;
    }
}

public enum SessionKind { User, Admin }

/// <summary>
/// A signed-in browser. Only the SHA-256 of its token is kept. A person's
/// session lives 30 days, sliding; an admin's 30 minutes idle and 8 hours at
/// most (README.md 2, 4).
/// </summary>
public sealed record Session(Guid Id, Guid UserId, byte[] TokenHash, SessionKind Kind, string Device, string? Address,
                             DateTimeOffset Created, DateTimeOffset LastUsed, DateTimeOffset Expires)
{
    public static readonly TimeSpan UserLife = TimeSpan.FromDays(30);
    public static readonly TimeSpan AdminIdle = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan AdminMax = TimeSpan.FromHours(8);
    /// <summary>A session is touched (last used, sliding expiry) at most this often.</summary>
    public static readonly TimeSpan TouchEvery = TimeSpan.FromMinutes(1);

    public static Session Start(Guid id, Guid userId, byte[] tokenHash, SessionKind kind, string device, string? address, DateTimeOffset now) =>
        new(id, userId, tokenHash, kind, device, address, now, now, now + (kind == SessionKind.Admin ? AdminMax : UserLife));

    public bool IsAlive(DateTimeOffset now) =>
        now < Expires && (Kind == SessionKind.User || now - LastUsed < AdminIdle);

    /// <summary>Used now: a person's session slides 30 days on; an admin's only resets its idle time.</summary>
    public Session Touch(DateTimeOffset now) =>
        this with { LastUsed = now, Expires = Kind == SessionKind.User ? now + UserLife : Expires };
}

public enum TokenPurpose { VerifyEmail, ResetPassword, ChangeEmail }

/// <summary>
/// A one-time link's token: only its hash is kept; it is taken (deleted) when
/// used. A change of e-mail carries the new address's key, never the address.
/// </summary>
public sealed record OneTimeToken(byte[] Hash, Guid UserId, TokenPurpose Purpose, byte[]? NewEmailKey, DateTimeOffset Created, DateTimeOffset Expires)
{
    public static readonly TimeSpan VerifyLife = TimeSpan.FromHours(24);
    public static readonly TimeSpan ResetLife = TimeSpan.FromMinutes(30);

    public static TimeSpan LifeOf(TokenPurpose p) => p == TokenPurpose.ResetPassword ? ResetLife : VerifyLife;
}

public enum BanKind { Ip, Account }

/// <summary>A block of an address or an account: why, how many times before (Level), until when (null: until lifted).</summary>
public sealed record Ban(Guid Id, BanKind Kind, string Target, string Reason, int Level, DateTimeOffset Created,
                         DateTimeOffset? Until, DateTimeOffset? Lifted)
{
    public bool IsActive(DateTimeOffset now) => Lifted is null && (Until is null || now < Until);
}

/// <summary>Who did what, when, from where. The address is kept only for Privacy:KeepDays, then erased.</summary>
public sealed record ActivityEvent(long Id, Guid? UserId, string Kind, DateTimeOffset At, string? Address, string? Detail);

/// <summary>The activity kinds, stable strings in the database.</summary>
public static class Activity
{
    public const string Register = "register";
    public const string Verify = "verify";
    public const string Login = "login";
    public const string LoginFailed = "login_failed";
    public const string Logout = "logout";
    public const string LogoutAll = "logout_all";
    public const string Recover = "recover";
    public const string PasswordReset = "password_reset";
    public const string PasswordChanged = "password_changed";
    public const string EmailChangeAsked = "email_change_asked";
    public const string EmailChanged = "email_changed";
    public const string Renamed = "renamed";
    public const string SessionEnded = "session_ended";
    public const string Exported = "exported";
    public const string Deleted = "deleted";
    public const string AdminLogin = "admin:login";
    /// <summary>Every admin action is "admin:&lt;action&gt;", its target in the detail.</summary>
    public static string Admin(string action) => "admin:" + action;
}
