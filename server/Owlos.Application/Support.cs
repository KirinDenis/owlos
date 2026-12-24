using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>Who is asking, as far as the server can tell: the client address and the browser's own words.</summary>
public sealed record Caller(string Address, string Device)
{
    public static readonly Caller Cli = new("cli", "command line");
}

/// <summary>
/// The ports and settings every use case shares - one object, so a use case's
/// constructor says what it is and not a list of eleven interfaces. A
/// singleton of the DI container, which fills this constructor itself.
/// </summary>
public sealed class Accounts
{
    /// <summary>The name an authenticator app shows beside an admin's code.</summary>
    public const string Issuer = "OWLOS";

    public Accounts(IUsers users,
                    ISessions sessions,
                    ITokens tokens,
                    IBans bans,
                    IActivity activity,
                    IMailer mailer,
                    IPasswordHasher hasher,
                    ITotp totp,
                    IAdminSecrets adminSecrets,
                    IThings things,
                    LiveHub live,
                    IClock clock,
                    IRandom random,
                    LoginThrottle throttle,
                    EmailKeys emailKeys,
                    IOptions<SiteOptions> site,
                    IOptions<AdminOptions> admin)
    {
        EmailKeys = emailKeys;
        Users = users;
        Sessions = sessions;
        Tokens = tokens;
        Bans = bans;
        Activity = activity;
        Mailer = mailer;
        Hasher = hasher;
        Totp = totp;
        AdminSecrets = adminSecrets;
        Things = things;
        Live = live;
        Clock = clock;
        Random = random;
        Throttle = throttle;
        SiteUrl = site.Value.Url.TrimEnd('/');
        RequireTotp = admin.Value.RequireTotp;
    }

    /// <summary>Addresses become keys here, in memory, for the one request that typed them (README.md 2).</summary>
    public EmailKeys EmailKeys { get; }
    public IUsers Users { get; }
    public ISessions Sessions { get; }
    public ITokens Tokens { get; }
    public IBans Bans { get; }
    public IActivity Activity { get; }
    public IMailer Mailer { get; }
    public IPasswordHasher Hasher { get; }
    public ITotp Totp { get; }
    public IAdminSecrets AdminSecrets { get; }
    /// <summary>A person's things (README.md 6): an account deleted takes its things with it.</summary>
    public IThings Things { get; }
    /// <summary>The news of the moment (LiveEvent): to the panels, the UDP gateway, the screens.</summary>
    public LiveHub Live { get; }
    public IClock Clock { get; }
    public IRandom Random { get; }
    public LoginThrottle Throttle { get; }

    /// <summary>Site:Url, for the links in mails.</summary>
    public string SiteUrl { get; }

    /// <summary>Admin:RequireTotp: whether an admin's sign-in needs the authenticator's code (false only on a developer's machine).</summary>
    public bool RequireTotp { get; }

    public DateTimeOffset Now => Clock.UtcNow;

    /// <summary>
    /// A controller's secret (docs/PROTOCOL.md 4): 32 random bytes. Its
    /// base64url text is the token (the HTTP report's bearer, the end of the
    /// setup line), of which only the SHA-256 is kept; the bytes are kept
    /// sealed (IBoardKeys).
    /// </summary>
    public (byte[] Secret, string Token, byte[] Hash) NewThingSecret()
    {
        byte[] secret = Random.Bytes(32);
        string token = Convert.ToBase64String(secret).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (secret, token, HashToken(token));
    }

    /// <summary>A secret token for a cookie or a link (32 random bytes, URL-safe) and the hash that is all we keep.</summary>
    public (string Token, byte[] Hash) NewToken()
    {
        string token = Convert.ToBase64String(Random.Bytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (token, HashToken(token));
    }

    public static byte[] HashToken(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public Guid NewId() => Guid.CreateVersion7(Now);

    public Task Log(Guid? userId, string kind, Caller caller, string? detail = null) =>
        Activity.Add(new ActivityEvent(0, userId, kind, Now, caller.Address, detail));

    /// <summary>A session started: its token goes into the cookie, only its hash into the database.</summary>
    public async Task<NewSession> StartSession(User user, SessionKind kind, Caller caller)
    {
        (string token, byte[] hash) = NewToken();
        Session s = Session.Start(NewId(), user.Id, hash, kind, Trim(caller.Device, 160), caller.Address, Now);
        await Sessions.Add(s);
        return new NewSession(token, s);
    }

    /// <summary>A one-time link's token, kept as a hash; the old links of that purpose stop working.</summary>
    public async Task<string> IssueToken(Guid userId, TokenPurpose purpose, byte[]? newEmailKey = null)
    {
        await Tokens.RemoveAllOf(userId, purpose);
        (string token, byte[] hash) = NewToken();
        await Tokens.Add(new OneTimeToken(hash, userId, purpose, newEmailKey, Now, Now + OneTimeToken.LifeOf(purpose)));
        return token;
    }

    /// <summary>The lockout's key of an address: its e-mail key, so not even memory holds the address longer than its request.</summary>
    public static string LockKey(byte[] emailKey) => "login:" + Convert.ToHexString(emailKey);

    /// <summary>
    /// The password rule without the address (a reset link, a change of
    /// password): the address is not kept, but a password that IS the
    /// account's address hashes to its key - refused all the same.
    /// </summary>
    public string? CheckPassword(string? password, User u)
    {
        if (PasswordPolicy.Check(password, "") is { } weak)
        {
            return weak;
        }

        if (EmailKeys.TryOf(password, out byte[]? k) && u.HasEmailKey(k))
        {
            return "A password must not be your e-mail address.";
        }

        return null;
    }

    public string Link(string what, string token) => $"{SiteUrl}/account.html#{what}={token}";

    /// <summary>A TOTP code for an admin: right now, and never a step used before.</summary>
    public async Task<bool> CheckTotp(Guid userId, string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        (byte[] Secret, long LastStep)? stored = await AdminSecrets.Get(userId);
        if (stored is not { } s)
        {
            return false;
        }

        long? step = Totp.Match(s.Secret, code.Trim(), Now);
        return step is { } st && st > s.LastStep && await AdminSecrets.Use(userId, st);
    }

    /// <summary>Hashing an unknown account's password anyway: a wrong e-mail takes as long as a wrong password.</summary>
    public void SpendTime(string password) => Hasher.Verify(password, DummyHash ??= Hasher.Hash("not a password of anyone"));
    private string? DummyHash;

    public static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
}

public sealed record NewSession(string Token, Session Session);

/// <summary>
/// Wrong passwords per account (README.md 2): 5 in 15 minutes -> 15 minutes
/// of waiting. Counted for an e-mail whether or not it is an account, so the
/// lockout says nothing about who is registered. Kept in the database
/// (ILoginLocks), so a restart forgives nobody - neither an account nor an
/// address (the IP guard's bans are there too).
/// </summary>
public sealed class LoginThrottle
{
    public const int MaxFails = 5;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Lock = TimeSpan.FromMinutes(15);

    private readonly ILoginLocks _locks;
    private readonly IClock _clock;

    public LoginThrottle(ILoginLocks locks, IClock clock)
    {
        _locks = locks;
        _clock = clock;
    }

    public async Task<TimeSpan?> Waiting(string key)
    {
        DateTimeOffset now = _clock.UtcNow;
        return await _locks.LockedUntil(key, now) is { } until ? until - now : null;
    }

    /// <summary>One more wrong password; the wait, when this one locked it.</summary>
    public async Task<TimeSpan?> Fail(string key)
    {
        DateTimeOffset now = _clock.UtcNow;
        if (await _locks.AddFail(key, now, Window) < MaxFails)
        {
            return null;
        }

        await _locks.Lock(key, now, now + Lock);
        return Lock;
    }

    public Task Clear(string key) => _locks.Remove(key);

    /// <summary>Forgets the old entries (Maintenance calls it).</summary>
    public Task<int> Sweep() => _locks.RemoveOld(_clock.UtcNow, Window);
}

/// <summary>
/// The words of every mail the site sends. Plain text; the link is the only
/// thing to click. Each goes to the address typed in that same request.
/// </summary>
public static class Mails
{
    public static Mail Verify(string to, string name, string link) => new(to, "OWLOS: confirm your e-mail",
        $"Hello {name},\r\n\r\nto confirm this is your address, open this link (it works for 24 hours, once):\r\n\r\n{link}\r\n\r\n" +
        "If you did not make an account at OWLOS, ignore this mail - nothing happens without the link.\r\n\r\n" +
        "OWLOS does not keep your address: only a key made from it, to recognise it when you type it again.\r\n\r\n" +
        "OWLOS\r\n");

    public static Mail AlreadyRegistered(string to, string link) => new(to, "OWLOS: you already have an account",
        $"Hello,\r\n\r\nsomeone (perhaps you) tried to make a OWLOS account with this address. You have one already.\r\n" +
        $"Sign in, or if you forgot the password, set a new one here (it works for 30 minutes, once):\r\n\r\n{link}\r\n\r\n" +
        "If it was not you, ignore this mail.\r\n\r\nOWLOS\r\n");

    public static Mail Reset(string to, string link) => new(to, "OWLOS: set a new password",
        $"Hello,\r\n\r\nto set a new password, open this link (it works for 30 minutes, once):\r\n\r\n{link}\r\n\r\n" +
        "Setting it signs you out everywhere. If you did not ask for it, ignore this mail - your password stays as it is.\r\n\r\n" +
        "OWLOS\r\n");

    public static Mail ChangeEmail(string to, string link) => new(to, "OWLOS: confirm your new e-mail",
        $"Hello,\r\n\r\nto make this the e-mail of your OWLOS account, open this link (it works for 24 hours, once):\r\n\r\n{link}\r\n\r\n" +
        "If you did not ask for it, ignore this mail.\r\n\r\nOWLOS\r\n");

    // No notices ("your password was changed", "new device", "blocked"): the
    // site keeps no address, so it writes only to the address typed in the
    // request that asks for a mail (README.md 2).
}

/// <summary>What one clean-up took away.</summary>
public sealed record CleanedUp(int Sessions, int Links, int Addresses, int Locks, int Readings, int Online);

/// <summary>
/// The hourly clean-up (Maintenance runs it): ended sessions and links out,
/// addresses older than Privacy:KeepDays erased from the activity (README.md 3),
/// the lockout's old counts forgotten, readings older than Things:KeepReadingsDays erased,
/// the controllers' online records (ThingLink) older than Boards:KeepLinksDays erased.
/// </summary>
public sealed class CleanUp
{
    private readonly Accounts _accounts;
    private readonly IReadings _readings;
    private readonly ILinks _links;
    private readonly int _keepDays;
    private readonly int _keepReadingsDays;
    private readonly int _keepLinksDays;

    public CleanUp(Accounts accounts, IReadings readings, ILinks links, IOptions<PrivacyOptions> privacy, IOptions<ThingsOptions> things,
                   IOptions<BoardsOptions> boards)
    {
        _accounts = accounts;
        _readings = readings;
        _links = links;
        _keepDays = privacy.Value.KeepDays;
        _keepReadingsDays = things.Value.KeepReadingsDays;
        _keepLinksDays = boards.Value.KeepLinksDays;
    }

    public async Task<CleanedUp> Handle()
    {
        DateTimeOffset now = _accounts.Now;
        int sessions = await _accounts.Sessions.RemoveExpired(now);
        int links = await _accounts.Tokens.RemoveExpired(now);
        int addresses = await _accounts.Activity.EraseAddressesBefore(now.AddDays(-_keepDays));
        int locks = await _accounts.Throttle.Sweep();
        int readings = await _readings.RemoveBefore(now.AddDays(-_keepReadingsDays));
        int online = await _links.RemoveBefore(now.AddDays(-_keepLinksDays));
        return new CleanedUp(sessions, links, addresses, locks, readings, online);
    }
}

/// <summary>What GET /health says: up, whether the database answers, the version - and nothing about the machine.</summary>
public sealed record HealthView(string Status, string Database, string Version);

/// <summary>
/// GET /health: for a monitor, not for people. "ok" when the database
/// answers; "degraded" when it does not (the reason goes to the server's
/// log, not into the answer).
/// </summary>
public sealed class CheckHealth
{
    private readonly IStoreHealth _store;
    private readonly ILogger<CheckHealth> _log;
    private readonly string _version;

    public CheckHealth(IStoreHealth store, ILogger<CheckHealth> log)
    {
        _store = store;
        _log = log;
        _version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "0";
    }

    public async Task<HealthView> Handle()
    {
        string? problem = await _store.Problem();
        if (problem is not null)
        {
            _log.LogWarning("health: the database does not answer: {Problem}", problem);
            return new HealthView("degraded", "down", _version);
        }

        return new HealthView("ok", "ok", _version);
    }
}
