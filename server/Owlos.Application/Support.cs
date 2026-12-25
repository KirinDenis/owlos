using System.Net;
using System.Net.Sockets;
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

    /// <summary>
    /// The lockout's keys of a sign-in (LoginThrottle): the account as tried from the caller's network, and the account as tried
    /// from everywhere. The account is its e-mail key, so not even memory holds the e-mail address longer than its request. The
    /// admin page's sign-in counts apart: wrong passwords on the public sign-in never lock an admin out of it.
    /// </summary>
    public static LockKeys LockKeys(byte[] emailKey, Caller caller, bool admin = false)
    {
        string account = (admin ? "admin:" : "login:") + Convert.ToHexString(emailKey);
        return new LockKeys(account + ":" + Network(caller.Address), account);
    }

    /// <summary>The network a sign-in comes from: an IPv4 address as it is, the /64 of an IPv6 one (a home or a phone has a whole /64).</summary>
    public static string Network(string address)
    {
        if (!IPAddress.TryParse(address, out IPAddress? ip))
        {
            return address;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (ip.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return ip.ToString();
        }

        byte[] bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }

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
    public async Task SpendTime(string password)
    {
        DummyHash ??= await Hasher.Hash("not a password of anyone");
        await Hasher.Verify(password, DummyHash);
    }

    private string? DummyHash;

    public static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
}

public sealed record NewSession(string Token, Session Session);

/// <summary>The lockout's two counts of one sign-in (Accounts.LockKeys): the account from the caller's network, and from everywhere.</summary>
public sealed record LockKeys(string Here, string Everywhere);

/// <summary>
/// Wrong passwords per account (README.md 2): 5 in 15 minutes from one
/// network -> 15 minutes of waiting there; 50 in 15 minutes from everywhere
/// (a guess spread over many networks) -> 15 minutes of waiting for everyone.
/// So a stranger's wrong passwords lock the stranger out, not the person.
/// Counted for an e-mail whether or not it is an account, so the lockout says
/// nothing about who is registered. The mails one address gets are counted
/// here too (MayMail): MailsPerDay at most, whoever asks. Kept in the database (ILoginLocks), so a
/// restart forgives nobody - neither an account nor an address (the IP
/// guard's bans are there too).
/// </summary>
public sealed class LoginThrottle
{
    public const int MaxFails = 5;
    public const int MaxFailsEverywhere = 50;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Lock = TimeSpan.FromMinutes(15);
    /// <summary>The mails one address gets in a day at most (README.md 2): a stranger cannot fill a mailbox from here.</summary>
    public const int MailsPerDay = 5;
    public static readonly TimeSpan MailDay = TimeSpan.FromDays(1);

    private readonly ILoginLocks _locks;
    private readonly IClock _clock;

    public LoginThrottle(ILoginLocks locks, IClock clock)
    {
        _locks = locks;
        _clock = clock;
    }

    /// <summary>How long this sign-in waits yet: the later of its two locks; null when neither is locked.</summary>
    public async Task<TimeSpan?> Waiting(LockKeys keys)
    {
        DateTimeOffset now = _clock.UtcNow;
        DateTimeOffset? here = await _locks.LockedUntil(keys.Here, now);
        DateTimeOffset? everywhere = await _locks.LockedUntil(keys.Everywhere, now);
        DateTimeOffset? until = here;
        if (everywhere is { } e && (until is null || e > until))
        {
            until = e;
        }

        return until is { } u ? u - now : null;
    }

    /// <summary>One more wrong password, on both counts; the wait, when this one locked either.</summary>
    public async Task<TimeSpan?> Fail(LockKeys keys)
    {
        DateTimeOffset now = _clock.UtcNow;
        bool here = await _locks.AddFail(keys.Here, now, Window) >= MaxFails;
        bool everywhere = await _locks.AddFail(keys.Everywhere, now, Window) >= MaxFailsEverywhere;
        if (here)
        {
            await _locks.Lock(keys.Here, now, now + Lock);
        }

        if (everywhere)
        {
            await _locks.Lock(keys.Everywhere, now, now + Lock);
        }

        return here || everywhere ? Lock : null;
    }

    /// <summary>
    /// A sign-in that passed: its network's count starts again. The count from everywhere does not: the person's own sign-in
    /// must not give a guess spread over many networks a fresh start.
    /// </summary>
    public Task Clear(LockKeys keys) => _locks.Remove(keys.Here);

    /// <summary>A new password set from the mail: both counts start again (whatever was guessed, it is not the password now).</summary>
    public async Task ClearAll(LockKeys keys)
    {
        await _locks.Remove(keys.Here);
        await _locks.Remove(keys.Everywhere);
    }

    /// <summary>
    /// One more mail to this address (by its e-mail key; the key holds no
    /// address): false when it has had MailsPerDay of them since the first of
    /// its day - nothing is sent then, and the asker hears what it always hears.
    /// </summary>
    public async Task<bool> MayMail(byte[] emailKey) =>
        await _locks.AddFail("mail:" + Convert.ToHexString(emailKey), _clock.UtcNow, MailDay) <= MailsPerDay;

    /// <summary>Forgets the old entries (Maintenance calls it): a day after their count began - the mails' day is the longest window.</summary>
    public Task<int> Sweep() => _locks.RemoveOld(_clock.UtcNow, MailDay);
}

/// <summary>
/// The words of every mail the site sends. Plain text; the link is the only
/// thing to click. Each goes to the address typed in that same request.
/// </summary>
public static class Mails
{
    // A mail to an address nobody has confirmed carries nothing the asker typed (not the name): the form sends no one's words.
    public static Mail Verify(string to, string link) => new(to, "OWLOS: confirm your e-mail",
        $"Hello,\r\n\r\nto confirm this is your address, open this link (it works for 24 hours, once):\r\n\r\n{link}\r\n\r\n" +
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
public sealed record CleanedUp(int Sessions, int Links, int Addresses, int Activity, int Locks, int Bans, int Unverified, int Readings, int Online)
{
    public int Total => Sessions + Links + Addresses + Activity + Locks + Bans + Unverified + Readings + Online;
}

/// <summary>
/// The hourly clean-up (Maintenance runs it): ended sessions and links out,
/// addresses older than Privacy:KeepDays erased from the activity (README.md 3)
/// and the activity itself after Privacy:KeepActivityDays, the lockout's old
/// counts forgotten, the guard's ended blocks once they make no next block
/// longer (Guard:MemoryDays), accounts whose address was never confirmed
/// deleted after Accounts:UnverifiedDays, readings older than
/// Things:KeepReadingsDays erased, the controllers' online records (ThingLink)
/// older than Boards:KeepLinksDays erased. Each step on its own: one that fails
/// is said in the log, and the others still run.
/// </summary>
public sealed class CleanUp
{
    /// <summary>The accounts never confirmed one clean-up deletes at most: more wait for the next hour.</summary>
    public const int UnverifiedPerRun = 200;

    private readonly Accounts _accounts;
    private readonly AccountWipe _wipe;
    private readonly IReadings _readings;
    private readonly ILinks _links;
    private readonly ILogger<CleanUp> _log;
    private readonly int _keepDays;
    private readonly int _keepActivityDays;
    private readonly int _unverifiedDays;
    private readonly TimeSpan _banMemory;
    private readonly int _keepReadingsDays;
    private readonly int _keepLinksDays;

    public CleanUp(Accounts accounts, AccountWipe wipe, IReadings readings, ILinks links, IOptions<PrivacyOptions> privacy,
                   IOptions<AccountsOptions> accountOptions, IOptions<GuardOptions> guard, IOptions<ThingsOptions> things,
                   IOptions<BoardsOptions> boards, ILogger<CleanUp> log)
    {
        _accounts = accounts;
        _wipe = wipe;
        _readings = readings;
        _links = links;
        _log = log;
        _keepDays = privacy.Value.KeepDays;
        _keepActivityDays = privacy.Value.KeepActivityDays;
        _unverifiedDays = accountOptions.Value.UnverifiedDays;
        _banMemory = guard.Value.Memory;
        _keepReadingsDays = things.Value.KeepReadingsDays;
        _keepLinksDays = boards.Value.KeepLinksDays;
    }

    public async Task<CleanedUp> Handle()
    {
        DateTimeOffset now = _accounts.Now;
        int sessions = await Step("ended sessions", () => _accounts.Sessions.RemoveExpired(now));
        int links = await Step("old links", () => _accounts.Tokens.RemoveExpired(now));
        int addresses = await Step("old addresses", () => _accounts.Activity.EraseAddressesBefore(now.AddDays(-_keepDays)));
        int activity = await Step("old activity", () => _accounts.Activity.RemoveBefore(now.AddDays(-_keepActivityDays)));
        int locks = await Step("old lockout counts", () => _accounts.Throttle.Sweep());
        int bans = await Step("old blocks", () => _accounts.Bans.RemoveEnded(now - _banMemory, now));
        int unverified = await Step("accounts never confirmed", () => Unverified(now.AddDays(-_unverifiedDays)));
        int readings = await Step("old readings", () => _readings.RemoveBefore(now.AddDays(-_keepReadingsDays)));
        int online = await Step("old online records", () => _links.RemoveBefore(now.AddDays(-_keepLinksDays)));
        return new CleanedUp(sessions, links, addresses, activity, locks, bans, unverified, readings, online);
    }

    /// <summary>Accounts made before then whose address was never confirmed: deleted as a person deletes their own.</summary>
    private async Task<int> Unverified(DateTimeOffset before)
    {
        IReadOnlyList<User> users = await _accounts.Users.Unverified(before, UnverifiedPerRun);
        foreach (User u in users)
        {
            await _wipe.Wipe(u);
        }

        return users.Count;
    }

    /// <summary>One step: a fault is said in the log and counts as nothing taken; the next step still runs.</summary>
    private async Task<int> Step(string what, Func<Task<int>> step)
    {
        try
        {
            return await step();
        }
        catch (Exception e)
        {
            _log.LogError(e, "clean-up: {What} failed", what);
            return 0;
        }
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
