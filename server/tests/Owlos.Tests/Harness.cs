using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Infrastructure;
using Owlos.Render;

namespace Owlos.Tests;

/// <summary>
/// A clock the test moves by hand - or, once Run is called, one that goes on in
/// real time from where it stood (the UDP tests: their resends wait real milliseconds).
/// </summary>
public sealed class FakeClock : IClock
{
    private DateTimeOffset _at = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private DateTimeOffset? _since;

    public DateTimeOffset UtcNow
    {
        get => _since is null ? _at : _at + (DateTimeOffset.UtcNow - _since.Value);
        set
        {
            _at = value;
            if (_since is not null)
            {
                _since = DateTimeOffset.UtcNow;
            }
        }
    }

    public void Advance(TimeSpan t) => UtcNow += t;

    public void Run()
    {
        _at = UtcNow;
        _since = DateTimeOffset.UtcNow;
    }
}

/// <summary>Every port in memory, a fake clock, a fast hasher: the accounts and the things, ready to be called.</summary>
public sealed partial class Harness
{
    public FakeClock Clock { get; } = new();
    public MemoryUsers Users { get; } = new();
    public MemorySessions Sessions { get; } = new();
    public MemoryTokens Tokens { get; } = new();
    public MemoryBans Bans { get; } = new();
    public MemoryActivity Activity { get; } = new();
    public MemoryAdminSecrets Secrets { get; } = new();
    public MemoryLoginLocks Locks { get; } = new();
    public MemoryThings Things { get; } = new();
    public MemoryReadings Readings { get; } = new();
    public MemoryLinks Links { get; } = new();
    public MemoryDashboards Dashboards { get; } = new();
    public MemoryScreens Screens { get; } = new();
    public ScreenFrames Frames { get; } = new();
    public LiveHub Live { get; } = new();
    public MemoryFirmwareBuilds Builds { get; } = new();
    public MemoryFirmwareUpdates Updates { get; } = new();
    public FakeFirmwareBuilder Builder { get; } = new();
    public FirmwareOptions Firmware { get; } = new();
    public MemoryMailer Mail { get; } = new();
    public Totp Totp { get; } = new();
    public Accounts A { get; }
    public IOptions<ThingsOptions> ThingsOptions { get; }
    public IOptions<ScreensOptions> ScreensOptions { get; } = Options.Create(new ScreensOptions());
    public IOptions<BoardsOptions> BoardsOptions { get; } = Options.Create(new BoardsOptions { PublicHost = "owl.test" });
    /// <summary>The catalog the server reads, from beside the tests (Infrastructure copies catalog/ there).</summary>
    public static Catalog Catalog { get; } = CatalogFiles.Beside();
    public IBoardKeys BoardKeys { get; }
    public SetupLines Lines { get; }
    public Caller Caller { get; } = new("203.0.113.5", "test browser");

    public const string Password = "correct horse battery";

    /// <summary>A fixed pepper for the tests (32 bytes 0..31).</summary>
    public static readonly byte[] Pepper = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
    public EmailKeys Keys { get; } = KeysOf(Pepper);

    /// <summary>The server's firmware key from the tests' pepper: the key of the test vector owltest checks too (FirmwareSignerTests).</summary>
    public FirmwareSigner Signer { get; } = new(KeysOf(Pepper));

    public Harness(bool requireTotp = true, ThingsOptions? things = null, IPasswordHasher? hasher = null)
    {
        ThingsOptions = Options.Create(things ?? new ThingsOptions());
        A = new Accounts(Users,
                         Sessions,
                         Tokens,
                         Bans,
                         Activity,
                         Mail,
                         hasher ?? FastHasher(),
                         Totp,
                         new SealedAdminSecrets(Secrets, Keys),
                         Things,
                         Live,
                         Clock,
                         new SystemRandom(),
                         new LoginThrottle(Locks, Clock),
                         Keys,
                         Options.Create(new SiteOptions { Url = "http://site.test" }),
                         Options.Create(new AdminOptions { RequireTotp = requireTotp }));
        BoardKeys = new SealedBoardKeys(Keys);
        Lines = new SetupLines(BoardsOptions, Options.Create(new SiteOptions { Url = "http://site.test" }));
    }

    /// <summary>The server's hasher, with few iterations: the tests sign in often.</summary>
    public static IPasswordHasher FastHasher() => new Pbkdf2Hasher(Options.Create(new AccountsOptions { Iterations = 1000 }));

    /// <summary>The e-mail keys of a pepper, as the server makes them from Accounts:Pepper.</summary>
    public static EmailKeys KeysOf(byte[] pepper) => new EmailKeys(Options.Create(new AccountsOptions { Pepper = Convert.ToBase64String(pepper) }));

    /// <summary>An IP guard over these bans: Guard:Points, Guard:Allow as given.</summary>
    public static IpGuard Guard(IBans bans, IClock clock, int points = 20, params string[] allow) =>
        new IpGuard(bans, clock, Options.Create(new GuardOptions { Points = points, Allow = allow }), NullLogger<IpGuard>.Instance);

    /// <summary>The e-mail key of an address, as the server makes it.</summary>
    public byte[] Key(string email)
    {
        Assert.True(Keys.TryOf(email, out byte[]? k));
        return k;
    }

    /// <summary>The account of an address, found the only way there is: by its key.</summary>
    public Task<User?> UserOf(string email) => Users.ByEmailKey(Key(email));

    public Task<Result<Done>> Register(string email, string password = Password, string? name = "Ada") =>
        new Register(A).Handle(new RegisterRequest(email, password, name), Caller);

    public Task<Result<SignedIn>> Login(string email, string password = Password, string? totp = null, bool admin = false) =>
        new Login(A).Handle(new LoginRequest(email, password, totp), Caller, admin);

    public async Task<Authed> Authed(string token, SessionKind kind = SessionKind.User)
    {
        Result<Authed> r = await new Authenticate(A).Handle(token, kind);
        Assert.True(r.Ok, r.Error?.Code);
        return r.Value!;
    }

    /// <summary>The token of the last link mailed to this address ("verify" or "reset").</summary>
    public string LastLink(string to, string what)
    {
        Mail mail = Mail.Sent.Last(m => m.To == to && m.Body.Contains($"#{what}="));
        return LinkRe().Match(mail.Body).Groups[2].Value;
    }

    /// <summary>A registered, verified, signed-in person.</summary>
    public async Task<(User User, string Token)> Person(string email = "owner@example.com")
    {
        Assert.True((await Register(email)).Ok);
        Assert.True((await new VerifyEmail(A).Handle(new TokenRequest(LastLink(email, "verify")), Caller)).Ok);
        Result<SignedIn> s = await Login(email);
        Assert.True(s.Ok, s.Error?.Code);
        return (s.Value!.User, s.Value.Token);
    }

    /// <summary>An admin, signed in to an admin session; its TOTP secret to make codes with.</summary>
    public async Task<(Authed Admin, byte[] Secret)> Admin(string email = "admin@example.com")
    {
        Result<AdminCredentials> c = await new CreateAdmin(A).Handle(email);
        Assert.True(c.Ok, c.Error?.Code);
        byte[] secret = Infrastructure.Totp.FromBase32(c.Value!.Secret);
        Result<SignedIn> s = await Login(email, c.Value.Password!, Code(secret), admin: true);
        Assert.True(s.Ok, s.Error?.Code);
        return (await Authed(s.Value!.Token, SessionKind.Admin), secret);
    }

    public string Code(byte[] secret) => Infrastructure.Totp.Code(secret, Infrastructure.Totp.StepOf(Clock.UtcNow));


    // The use cases of things, made as the DI container makes them.
    public EnrolThing EnrolThing() => new(A, BoardKeys, Lines, Catalog, Signer, ThingsOptions);

    public NewThingToken NewThingToken() => new(A, BoardKeys, Lines, Signer, ThingsOptions);

    public ReportThing ReportThing() => new(A, Readings, ThingsOptions);

    public SetWiring SetWiring() => new(A, Catalog, Screens);

    /// <summary>The painter the server uses (Owlos.Render): it holds nothing, so one serves every test.</summary>
    public static NativeScreenPainter Painter { get; } = new();

    public ScreenDrawer ScreenDrawer() => new(A, Catalog, Screens, Dashboards, Readings, Painter, Frames, ThingsOptions, ScreensOptions);

    public SetScreen SetScreen() => new(A, Catalog, Screens, Dashboards, Frames, ThingsOptions);

    public ListScreens ListScreens() => new(A, Catalog, Screens, Frames, ThingsOptions);

    public GetScreenPicture GetScreenPicture() => new(A, Catalog, Screens, Frames, ScreenDrawer(), Painter);
    public GetScreenBuild GetScreenBuild() => new(A, Catalog, Screens, Frames, ScreenDrawer());

    public GetScreenTwin GetScreenTwin() => new(A, Catalog, Screens, Frames, ScreenDrawer(), ThingsOptions);
    public DraftScreen DraftScreen() => new(A, Catalog, Screens, Frames, ScreenDrawer(), ThingsOptions);

    private FirmwareQueue? _queue;

    /// <summary>The builds' queue: one, as the server has one.</summary>
    public FirmwareQueue Queue => _queue ??= new FirmwareQueue(Builds, Builder, Clock, Live);

    public AccountWipe AccountWipe() => new(A, Dashboards, Builds, Updates, Builder);

    public DeleteAccount DeleteAccount() => new(A, AccountWipe());

    public AdminDeleteUser AdminDeleteUser() => new(A, AccountWipe());

    public ExportData ExportData() => new(A, Dashboards, Builds, Updates);

    public StartBuild StartBuild() => new(A, Catalog, GetScreenBuild(), Builds, Builder, Queue, Live, Options.Create(Firmware));

    public ListBuilds ListBuilds() => new(A, Builds, Builder, Updates, Signer);

    public GetBuild GetBuild() => new(Builds, Builder);

    public SendFirmware SendFirmware() => new(A, GetBuild(), Builder, Updates, Signer, ThingsOptions);

    public BoardFirmware BoardFirmware() => new(A, Updates, Builds, Builder, Signer);

    public BoardHello BoardHello() => new(A, Links, BoardKeys, NullLogger<BoardHello>.Instance);
    /// <summary>A thing enrolled by this person: its view and its token.</summary>
    public async Task<ThingWithToken> Enrol(Authed me, string name = "Kitchen")
    {
        Result<ThingWithToken> r = await EnrolThing().Handle(me, new EnrolRequest(name), Caller);
        Assert.True(r.Ok, r.Error?.Code);
        return r.Value!;
    }

    /// <summary>The thing of a token, as the server's thing sign-in finds it.</summary>
    public async Task<Thing> ThingOf(string token)
    {
        Result<Thing> r = await new AuthenticateThing(A).Handle(token);
        Assert.True(r.Ok, r.Error?.Code);
        return r.Value!;
    }

    /// <summary>A report from the thing of this token.</summary>
    public async Task<Result<ReportAnswer>> Report(string token, params ReportedProperty[] properties)
    {
        Thing t = await ThingOf(token);
        return await ReportThing().Handle(t, new ReportRequest("esp32s3", "owlos 2.0.0", properties));
    }

    [GeneratedRegex("#(verify|reset)=([A-Za-z0-9_-]+)")]
    private static partial Regex LinkRe();
}
