using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Infrastructure;
using Owlos.Server.Startup;
using Owlos.Server.Endpoints;
using Owlos.Server.Security;

namespace Owlos.Tests;

public class TotpTests
{
    // RFC 6238 Appendix B, the SHA1 rows: the secret "12345678901234567890", 8 digits.
    [Theory]
    [InlineData(59L, "94287082")]
    [InlineData(1111111109L, "07081804")]
    [InlineData(1111111111L, "14050471")]
    [InlineData(1234567890L, "89005924")]
    [InlineData(2000000000L, "69279037")]
    [InlineData(20000000000L, "65353130")]
    public void Rfc6238_sha1_vectors(long unixTime, string expected)
    {
        byte[] secret = Encoding.ASCII.GetBytes("12345678901234567890");
        Assert.Equal(expected, Totp.Code(secret, unixTime / 30, 8));
        Assert.Equal(expected[2..], Totp.Code(secret, unixTime / 30, 6));   // 6 digits: the last six
    }

    [Fact]
    public void Rfc4226_hotp_vectors()
    {
        byte[] secret = Encoding.ASCII.GetBytes("12345678901234567890");
        string[] expected = ["755224", "287082", "359152", "969429", "338314", "254676", "287922", "162583", "399871", "520489"];
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], Totp.Code(secret, i));
        }
    }

    [Fact]
    public void Match_takes_one_step_either_side_and_nothing_else()
    {
        Totp t = new Totp();
        byte[] secret = Encoding.ASCII.GetBytes("12345678901234567890");
        DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(1111111111);
        long step = Totp.StepOf(now);
        Assert.Equal(step, t.Match(secret, "050471", now));
        Assert.Equal(step - 1, t.Match(secret, Totp.Code(secret, step - 1), now));
        Assert.Equal(step + 1, t.Match(secret, Totp.Code(secret, step + 1), now));
        Assert.Null(t.Match(secret, Totp.Code(secret, step + 2), now));
        Assert.Null(t.Match(secret, "12345", now));
        Assert.Null(t.Match(secret, "abcdef", now));
    }

    [Fact]
    public void Base32_rfc4648_vectors_and_round_trip()
    {
        Totp t = new Totp();
        Assert.Equal("MZXW6YTBOI", t.Base32(Encoding.ASCII.GetBytes("foobar")));
        Assert.Equal("MY", t.Base32(Encoding.ASCII.GetBytes("f")));
        byte[] s = t.NewSecret();
        Assert.Equal(s, Totp.FromBase32(t.Base32(s)));
    }
}

public class HasherTests
{
    [Fact]
    public async Task Hash_keeps_its_parameters_and_verifies()
    {
        Pbkdf2Hasher h = new Pbkdf2Hasher(Options.Create(new AccountsOptions { Iterations = 1000 }));
        string stored = await h.Hash("correct horse battery");
        string[] parts = stored.Split('$');
        Assert.Equal("pbkdf2-sha256", parts[0]);
        Assert.Equal("1000", parts[1]);
        Assert.Equal(16, Convert.FromBase64String(parts[2]).Length);
        Assert.Equal(32, Convert.FromBase64String(parts[3]).Length);
        Assert.Equal((true, false), await h.Verify("correct horse battery", stored));
        Assert.Equal((false, false), await h.Verify("wrong", stored));
        Assert.NotEqual(stored, await h.Hash("correct horse battery"));   // a new salt every time
        Assert.Equal((false, false), await h.Verify("x", "garbage"));
    }

    [Fact]
    public async Task Default_is_600000_and_older_hashes_ask_for_a_rehash()
    {
        Assert.Equal(600_000, Pbkdf2Hasher.DefaultIterations);
        string old = await new Pbkdf2Hasher(Options.Create(new AccountsOptions { Iterations = 1000 })).Hash("correct horse battery");
        Assert.Equal((true, true), await new Pbkdf2Hasher(Options.Create(new AccountsOptions { Iterations = 2000 })).Verify("correct horse battery", old));
    }
}

public class RuleTests
{
    [Theory]
    [InlineData("A@Example.COM", true)]
    [InlineData("first.last+tag@sub.example.org", true)]
    [InlineData("x@y.z", false)]
    [InlineData("@example.com", false)]
    [InlineData("a@example.", false)]
    public void Email_shapes(string email, bool ok) => Assert.Equal(ok, EmailAddress.TryNormalize(email, out _));

    [Fact]
    public void Password_policy()
    {
        Assert.Null(PasswordPolicy.Check("correct horse battery", "a@example.com"));
        Assert.NotNull(PasswordPolicy.Check("123456789", "a@example.com"));
        Assert.NotNull(PasswordPolicy.Check("QWERTYUIOP", "a@example.com"));
        Assert.NotNull(PasswordPolicy.Check("someone@example.com", "someone@example.com"));
        Assert.NotNull(PasswordPolicy.Check(new string('a', 5) + new string('b', 6), "a@example.com"));
        Assert.NotNull(PasswordPolicy.Check(new string('x', 201) + "y", "a@example.com"));
    }
}

public class IpGuardTests
{
    private static (IpGuard Guard, FakeClock Clock, MemoryBans Bans) Make(string allow = "")
    {
        FakeClock clock = new FakeClock();
        MemoryBans bans = new MemoryBans();
        return (Harness.Guard(bans, clock, 20, allow.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)), clock, bans);
    }

    private static async Task<Ban?> Hit(IpGuard g, string addr, int times, string sign = Sign.WrongPassword)
    {
        Ban? ban = null;
        for (int i = 0; i < times; i++)
        {
            ban ??= await g.Point(addr, sign);
        }

        return ban;
    }

    [Fact]
    public async Task Blocks_escalate_15_minutes_1_hour_24_hours()
    {
        (IpGuard g, FakeClock clock, MemoryBans bans) = Make();
        Assert.Null(await Hit(g, "198.51.100.1", 6));                    // 18 points
        Ban? first = await g.Point("198.51.100.1", Sign.WrongPassword);   // 21: blocked
        Assert.NotNull(first);
        Assert.Equal(1, first.Level);
        Assert.Equal(TimeSpan.FromMinutes(15), first.Until - clock.UtcNow);
        Assert.True(g.IsBlocked("198.51.100.1", out _));
        Assert.Contains("wrong_password x7", first.Reason);
        clock.Advance(TimeSpan.FromMinutes(16));
        Assert.False(g.IsBlocked("198.51.100.1", out _));

        Ban? second = await Hit(g, "198.51.100.1", 7);
        Assert.Equal(TimeSpan.FromHours(1), second!.Until - clock.UtcNow);
        clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));
        Ban? third = await Hit(g, "198.51.100.1", 7);
        Assert.Equal(TimeSpan.FromHours(24), third!.Until - clock.UtcNow);
        clock.Advance(TimeSpan.FromHours(25));
        Ban? fourth = await Hit(g, "198.51.100.1", 7);
        Assert.Equal(TimeSpan.FromHours(24), fourth!.Until - clock.UtcNow);   // 24 h stays the longest
        Assert.Equal(4, await bans.CountSince(BanKind.Ip, "198.51.100.1", DateTimeOffset.MinValue));
        Assert.False(g.IsBlocked("198.51.100.2", out _));
    }

    [Fact]
    public async Task Points_older_than_the_window_are_forgotten()
    {
        (IpGuard g, FakeClock clock, MemoryBans _) = Make();
        await Hit(g, "198.51.100.1", 6);
        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Null(await Hit(g, "198.51.100.1", 6));
        Assert.False(g.IsBlocked("198.51.100.1", out _));
    }

    [Fact]
    public async Task The_allow_list_is_never_blocked()
    {
        (IpGuard g, FakeClock _, MemoryBans _) = Make("10.0.0.0/8, ::1");
        Assert.Null(await Hit(g, "10.1.2.3", 50));
        Assert.Null(await Hit(g, "::1", 50));
        Assert.False(g.IsBlocked("10.1.2.3", out _));
    }

    [Fact]
    public async Task A_restart_keeps_the_block_and_an_admin_lifts_it()
    {
        (IpGuard g, FakeClock clock, MemoryBans bans) = Make();
        Ban? ban = await Hit(g, "198.51.100.9", 7);
        IpGuard again = Harness.Guard(bans, clock);
        await again.Load();
        Assert.True(again.IsBlocked("198.51.100.9", out _));
        Assert.NotNull(await again.Lift(ban!.Id));
        Assert.False(again.IsBlocked("198.51.100.9", out _));
        Assert.Empty(await again.Active());
    }

    [Fact]
    public async Task Signs_weigh_differently()
    {
        (IpGuard g, FakeClock _, MemoryBans _) = Make();
        Assert.Null(await Hit(g, "198.51.100.3", 19, Sign.NotFound));    // a 404 is one point
        Assert.NotNull(await g.Point("198.51.100.3", Sign.NotFound));
        Assert.Equal(4, Sign.Weight(Sign.TooBig));
    }
}

public class ServerRuleTests
{
    [Fact]
    public void The_global_limiter_is_per_address()
    {
        Microsoft.AspNetCore.RateLimiting.RateLimiterOptions o = new Microsoft.AspNetCore.RateLimiting.RateLimiterOptions();
        RateLimits.Configure(o, new LimitsOptions { GlobalPerMinute = 3, AuthPerMinute = 2, StrictPerMinute = 1 });
        ServiceCollection services = new ServiceCollection();
        services.AddSingleton(new ClientAddresses(Options.Create(new NetOptions()), NullLogger<ClientAddresses>.Instance));
        IServiceProvider sp = services.BuildServiceProvider();
        HttpContext one = From("198.51.100.1");
        HttpContext two = From("198.51.100.2");
        one.RequestServices = sp;
        two.RequestServices = sp;
        for (int i = 0; i < 3; i++)
        {
            Assert.True(o.GlobalLimiter!.AttemptAcquire(one).IsAcquired);
        }

        Assert.False(o.GlobalLimiter!.AttemptAcquire(one).IsAcquired);
        Assert.True(o.GlobalLimiter!.AttemptAcquire(two).IsAcquired);
    }

    private static HttpContext From(string remote, string? forwarded = null)
    {
        DefaultHttpContext ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        if (forwarded is not null)
        {
            ctx.Request.Headers["X-Forwarded-For"] = forwarded;
        }

        return ctx;
    }

    [Fact]
    public void X_Forwarded_For_counts_only_from_a_listed_proxy()
    {
        ClientAddresses a = new ClientAddresses(Options.Create(new NetOptions { Proxies = new[] { "10.0.0.0/8" } }), NullLogger<ClientAddresses>.Instance);
        Assert.Equal("203.0.113.7", a.Of(From("127.0.0.1", "203.0.113.7")));                    // the machine itself is always one
        Assert.Equal("203.0.113.7", a.Of(From("127.0.0.1", "1.2.3.4, 203.0.113.7, 10.0.0.5")));   // the nearest that is not a proxy
        Assert.Equal("198.51.100.1", a.Of(From("198.51.100.1", "203.0.113.7")));                 // not a proxy: its own
        Assert.Equal("127.0.0.1", a.Of(From("127.0.0.1")));
        Assert.Equal("127.0.0.1", a.Of(From("::ffff:127.0.0.1", "garbage")));
    }

    [Fact]
    public void Nothing_listed_the_machine_itself_is_a_proxy_and_an_unlisted_one_is_said_once()
    {
        ListLogger<ClientAddresses> log = new ListLogger<ClientAddresses>();
        ClientAddresses a = new ClientAddresses(Options.Create(new NetOptions()), log);
        Assert.Equal("203.0.113.7", a.Of(From("127.0.0.1", "203.0.113.7")));   // Caddy on the same machine
        Assert.Equal("203.0.113.7", a.Of(From("::1", "203.0.113.7")));
        Assert.Empty(log.Lines);
        Assert.Equal("172.17.0.2", a.Of(From("172.17.0.2", "203.0.113.7")));   // a proxy in a container, not listed: its own
        Assert.Equal("172.17.0.2", a.Of(From("172.17.0.2", "203.0.113.8")));
        Assert.Single(log.Lines);
        Assert.Contains("172.17.0.2", log.Lines[0]);
        Assert.Equal("198.51.100.1", a.Of(From("198.51.100.1", "203.0.113.7"))); // anyone on the internet may send the header
        Assert.Single(log.Lines);
    }

    [Fact]
    public void Error_codes_have_stable_statuses()
    {
        Assert.Equal(401, EndpointHelpers.Status(Errors.BadPassword));
        Assert.Equal(423, EndpointHelpers.Status(Errors.Locked));
        Assert.Equal(403, EndpointHelpers.Status(Errors.Blocked));
        Assert.Equal(429, EndpointHelpers.Status(Errors.RateLimited));
        Assert.Equal(503, EndpointHelpers.Status(Errors.NoDatabase));
        Assert.Equal(400, EndpointHelpers.Status(Errors.WeakPassword));
        Assert.Equal(401, EndpointHelpers.Status(Errors.BadThingToken));
        Assert.Equal(403, EndpointHelpers.Status(Errors.NotVerified));
        Assert.Equal(409, EndpointHelpers.Status(Errors.ReadOnly));
        Assert.Equal(409, EndpointHelpers.Status(Errors.TooMany));
        Assert.Equal(400, EndpointHelpers.Status(Errors.BadProperty));
        Assert.Equal(400, EndpointHelpers.Status(Errors.BadValue));
    }

    [Fact]
    public void The_csp_takes_this_site_only()
    {
        string csp = Shield.DefaultCsp;
        // this site's WebAssembly may be compiled (the screens' twin); no string ever runs as code
        Assert.Contains("script-src 'self' 'wasm-unsafe-eval';", csp);
        Assert.Contains("connect-src 'self';", csp);
        Assert.Contains("img-src 'self' data: blob:", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.DoesNotContain("'unsafe-eval'", csp);
        Assert.DoesNotContain("ws:", csp);
    }
}

public class ProbeTests
{
    [Theory]
    [InlineData("/.env")]
    [InlineData("/.git/config")]
    [InlineData("/wp-login.php")]
    [InlineData("/wp-admin/")]
    [InlineData("/phpmyadmin/index.php")]
    [InlineData("/cgi-bin/luci")]
    [InlineData("/vendor/phpunit/phpunit/src/Util/PHP/eval-stdin.php")]
    [InlineData("/backup.sql")]
    [InlineData("/HNAP1")]
    [InlineData("/api/.env")]
    [InlineData("/api/.git/config")]
    [InlineData("/actuator/health")]
    public void Scanner_paths_are_probes(string path) => Assert.True(Shield.IsProbe(path));

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/.github/")]
    [InlineData("/js/things.js")]
    [InlineData("/.well-known/security.txt")]
    [InlineData("/api/register")]
    [InlineData("/api/thing/report")]
    [InlineData("/api/things/6f1c2a/readings/bme280/temperature")]
    [InlineData("/api/things/6f1c2a/properties/actuator/on")]
    [InlineData("/api/things/6f1c2a/readings/telescope/angle")]
    public void Our_paths_are_not(string path) => Assert.False(Shield.IsProbe(path));

    [Fact]
    public void No_file_of_the_site_is_a_probe()
    {
        string web = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "web"));
        Assert.True(Directory.Exists(web), web);
        foreach (string f in Directory.EnumerateFiles(web, "*", SearchOption.AllDirectories))
        {
            string url = "/" + Path.GetRelativePath(web, f).Replace(Path.DirectorySeparatorChar, '/');
            Assert.False(Shield.IsProbe(url), url);
        }
    }

    [Theory]
    [InlineData("sqlmap/1.7.2#stable (https://sqlmap.org)", true)]
    [InlineData("Mozilla/5.0 (compatible; Nmap Scripting Engine)", true)]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/130.0", false)]
    [InlineData("curl/8.4.0", false)]
    [InlineData("", false)]
    public void Scanner_agents(string ua, bool scanner) => Assert.Equal(scanner, Shield.IsScannerAgent(ua));

    [Theory]
    [InlineData("/favicon.ico", true)]
    [InlineData("/robots.txt", true)]
    [InlineData("/apple-touch-icon-precomposed.png", true)]
    [InlineData("/missing.js", false)]
    public void Files_the_browser_asks_by_itself(string path, bool own) => Assert.Equal(own, Shield.AskedByTheBrowser(path));

    [Fact]
    public void Three_probes_block() => Assert.True(3 * Sign.Weight(Sign.Probe) >= 20 && 2 * Sign.Weight(Sign.Probe) < 20);
}

public class SealedSecretTests
{
    [Fact]
    public async Task An_admins_secret_is_stored_sealed_and_still_makes_codes()
    {
        Harness h = new Harness();
        (Authed admin, byte[] secret) = await h.Admin();
        (byte[] Secret, long LastStep)? raw = await h.Secrets.Get(admin.User.Id);
        Assert.NotNull(raw);
        Assert.True(SealedAdminSecrets.IsSealed(raw.Value.Secret));
        Assert.Equal(-1, raw.Value.Secret.AsSpan().IndexOf(secret));      // the bare secret is nowhere in what is kept
    }

    [Fact]
    public async Task A_sealed_secret_opens_only_for_its_own_admin_and_key()
    {
        MemoryAdminSecrets store = new MemoryAdminSecrets();
        EmailKeys keys = Harness.KeysOf(Harness.Pepper);
        SealedAdminSecrets sealedStore = new SealedAdminSecrets(store, keys);
        Guid a = Guid.NewGuid();
        Guid b = Guid.NewGuid();
        byte[] secret = Enumerable.Range(1, 20).Select(i => (byte)i).ToArray();
        await sealedStore.Set(a, secret, DateTimeOffset.UtcNow);
        Assert.Equal(secret, (await sealedStore.Get(a))!.Value.Secret);

        // The same box moved to another admin's row does not open.
        await store.Set(b, (await store.Get(a))!.Value.Secret, DateTimeOffset.UtcNow);
        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => sealedStore.Get(b));

        // Another pepper's key does not open it.
        SealedAdminSecrets other = new SealedAdminSecrets(store, Harness.KeysOf(Enumerable.Repeat((byte)7, 32).ToArray()));
        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => other.Get(a));
    }

    [Fact]
    public async Task A_bare_secret_from_before_is_read_and_sealed_in_place()
    {
        MemoryAdminSecrets store = new MemoryAdminSecrets();
        SealedAdminSecrets sealedStore = new SealedAdminSecrets(store, Harness.KeysOf(Harness.Pepper));
        Guid id = Guid.NewGuid();
        byte[] secret = Enumerable.Range(1, 20).Select(i => (byte)i).ToArray();
        await store.Set(id, secret, DateTimeOffset.UtcNow);
        await store.Use(id, 1234);
        (byte[] Secret, long LastStep)? got = await sealedStore.Get(id);
        Assert.Equal(secret, got!.Value.Secret);
        (byte[] Secret, long LastStep) now = (await store.Get(id))!.Value;
        Assert.True(SealedAdminSecrets.IsSealed(now.Secret));
        Assert.Equal(1234, now.LastStep);                                  // a used code stays used
    }

    [Fact]
    public void Derived_keys_differ_by_purpose()
    {
        EmailKeys k = Harness.KeysOf(Harness.Pepper);
        Assert.NotEqual(k.Derive("totp seal v1"), k.Derive("something else"));
        Assert.Equal(k.Derive("totp seal v1"), k.Derive("totp seal v1"));
    }
}

public class LockoutTests
{
    [Fact]
    public async Task The_lockout_lives_in_the_store_and_a_new_throttle_still_sees_it()
    {
        Harness h = new Harness();
        await h.Person("owner@example.com");
        for (int i = 0; i < 5; i++)
        {
            await h.Login("owner@example.com", "wrong password x");
        }

        // A restart: a new throttle over the same store.
        LoginThrottle again = new LoginThrottle(h.Locks, h.Clock);
        Assert.NotNull(await again.Waiting(Accounts.LockKeys(h.Key("owner@example.com"), h.Caller)));
        h.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Null(await again.Waiting(Accounts.LockKeys(h.Key("owner@example.com"), h.Caller)));
        Assert.True((await h.Login("owner@example.com")).Ok);
    }

    [Fact]
    public async Task A_stranger_s_wrong_passwords_lock_the_stranger_out_not_the_person()
    {
        Harness h = new Harness();
        await h.Person("owner@example.com");
        Caller stranger = new Caller("198.51.100.7", "a script");
        for (int i = 0; i < LoginThrottle.MaxFails; i++)
        {
            await From(h, stranger, "wrong password x");
        }

        Assert.Equal(Errors.Locked, (await From(h, stranger, Harness.Password)).Error?.Code);   // there even the right one waits
        Assert.True((await h.Login("owner@example.com")).Ok);                                      // the person, from home, does not
    }

    [Fact]
    public async Task A_guess_spread_over_many_networks_locks_the_account_everywhere()
    {
        Harness h = new Harness();
        await h.Person("owner@example.com");
        for (int n = 0; n < LoginThrottle.MaxFailsEverywhere / LoginThrottle.MaxFails; n++)
        {
            Caller one = new Caller($"198.51.100.{10 + n}", "a script");
            for (int i = 0; i < LoginThrottle.MaxFails; i++)
            {
                await From(h, one, "wrong password x");
            }
        }

        Assert.Equal(Errors.Locked, (await h.Login("owner@example.com")).Error?.Code);
        h.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.True((await h.Login("owner@example.com")).Ok);
    }

    [Fact]
    public async Task Wrong_passwords_on_the_public_sign_in_never_lock_the_admin_page_s()
    {
        Harness h = new Harness();
        await h.Person("owner@example.com");
        for (int i = 0; i < LoginThrottle.MaxFailsEverywhere; i++)
        {
            await From(h, new Caller($"198.51.100.{10 + i}", "a script"), "wrong password x");
        }

        LockKeys page = Accounts.LockKeys(h.Key("owner@example.com"), h.Caller, admin: true);
        Assert.NotNull(await h.A.Throttle.Waiting(Accounts.LockKeys(h.Key("owner@example.com"), h.Caller)));
        Assert.Null(await h.A.Throttle.Waiting(page));
    }

    [Fact]
    public void A_network_is_an_ipv4_address_or_an_ipv6_slash_64()
    {
        Assert.Equal("198.51.100.7", Accounts.Network("198.51.100.7"));
        Assert.Equal("198.51.100.7", Accounts.Network("::ffff:198.51.100.7"));
        Assert.Equal(Accounts.Network("2001:db8:1:2:aaaa::1"), Accounts.Network("2001:db8:1:2:bbbb:cccc:dddd:2"));
        Assert.NotEqual(Accounts.Network("2001:db8:1:2::1"), Accounts.Network("2001:db8:1:3::1"));
        Assert.Equal("cli", Accounts.Network("cli"));
    }

    [Fact]
    public async Task Old_counts_are_swept()
    {
        Harness h = new Harness();
        LoginThrottle t = new LoginThrottle(h.Locks, h.Clock);
        await t.Fail(new LockKeys("login:AA:198.51.100.7", "login:AA"));
        h.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(0, await t.Sweep());                                      // kept a day: the mails' day is the longest window
        h.Clock.Advance(LoginThrottle.MailDay);
        Assert.Equal(2, await t.Sweep());
        Assert.Equal(1, await h.Locks.AddFail("login:AA", h.Clock.UtcNow, TimeSpan.FromMinutes(15)));
    }

    private static Task<Result<SignedIn>> From(Harness h, Caller caller, string password) =>
        new Login(h.A).Handle(new LoginRequest("owner@example.com", password, null), caller);
}

public class GuardJournalTests
{
    [Fact]
    public async Task Counted_signs_are_journaled_newest_first_with_what_was_asked()
    {
        Harness h = new Harness();
        IpGuard guard = Harness.Guard(h.Bans, h.Clock, 20, "127.0.0.1");
        await guard.Point("198.51.100.1", Sign.Probe, where: "GET /.env", agent: "zgrab/0.x");
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        await guard.Point("198.51.100.2", Sign.NotFound, where: "GET /nope");
        await guard.Point("127.0.0.1", Sign.Probe, where: "GET /.env");               // allowed: never counted, never journaled
        IReadOnlyList<IpGuard.Event> r = guard.Recent();
        Assert.Equal(2, r.Count);
        Assert.Equal("198.51.100.2", r[0].Address);
        Assert.Equal("GET /.env", r[1].Where);
        Assert.Equal("zgrab/0.x", r[1].Agent);
        Assert.Equal(7, r[1].Points);
    }

    [Fact]
    public async Task The_journal_keeps_only_the_last_ones()
    {
        Harness h = new Harness();
        IpGuard guard = Harness.Guard(h.Bans, h.Clock, int.MaxValue);
        for (int i = 0; i < IpGuard.RecentKept + 50; i++)
        {
            await guard.Point($"198.51.100.{i % 200}", Sign.NotFound, where: "GET /" + i);
        }

        IReadOnlyList<IpGuard.Event> r = guard.Recent(IpGuard.RecentKept + 100);
        Assert.Equal(IpGuard.RecentKept, r.Count);
        Assert.Equal("GET /" + (IpGuard.RecentKept + 49), r[0].Where);
    }

    [Fact]
    public async Task An_admin_blocks_an_address_by_hand_and_lifts_it()
    {
        Harness h = new Harness();
        (Authed admin, byte[] _) = await h.Admin();
        IpGuard guard = Harness.Guard(h.Bans, h.Clock, 20, "127.0.0.1", "::1");
        BlockAddress block = new BlockAddress(h.A, guard);

        Result<Ban> r = await block.Handle(admin, new BlockAddressRequest("::ffff:198.51.100.9", 24, "scanning us"), h.Caller);
        Assert.True(r.Ok, r.Error?.Message);
        Assert.Equal("198.51.100.9", r.Value!.Target);                               // a mapped IPv4 is the IPv4
        Assert.Equal(0, r.Value.Level);
        Assert.True(guard.IsBlocked("198.51.100.9", out DateTimeOffset until));
        Assert.Equal(h.Clock.UtcNow.AddHours(24), until);

        Result<Ban> forever = await block.Handle(admin, new BlockAddressRequest("198.51.100.10", 0, "for good"), h.Caller);
        Assert.Null(forever.Value!.Until);
        h.Clock.Advance(TimeSpan.FromDays(400));
        Assert.True(guard.IsBlocked("198.51.100.10", out _));
        Assert.True((await new LiftBlock(h.A, guard).Handle(admin, forever.Value.Id, h.Caller)).Ok);
        Assert.False(guard.IsBlocked("198.51.100.10", out _));

        // A new guard (a restart) loads the by-hand block from the store.
        Result<Ban> r2 = await block.Handle(admin, new BlockAddressRequest("198.51.100.11", 0, "again"), h.Caller);
        IpGuard again = Harness.Guard(h.Bans, h.Clock);
        await again.Load();
        Assert.True(again.IsBlocked("198.51.100.11", out _));
        Assert.True(r2.Ok);
    }

    [Theory]
    [InlineData("not an address", 24, "x", Errors.BadRequest)]
    [InlineData("198.51.100.9", 24, "", Errors.BadRequest)]
    [InlineData("198.51.100.9", -1, "x", Errors.BadRequest)]
    [InlineData("198.51.100.9", 9000, "x", Errors.BadRequest)]
    [InlineData("127.0.0.1", 24, "x", Errors.Conflict)]
    [InlineData("203.0.113.5", 24, "x", Errors.Conflict)]                            // the admin's own (Harness.Caller)
    public async Task A_block_by_hand_is_refused_when_wrong(string address, int hours, string reason, string code)
    {
        Harness h = new Harness();
        (Authed admin, byte[] _) = await h.Admin();
        IpGuard guard = Harness.Guard(h.Bans, h.Clock, 20, "127.0.0.1");
        Result<Ban> r = await new BlockAddress(h.A, guard).Handle(admin, new BlockAddressRequest(address, hours, reason), h.Caller);
        Assert.False(r.Ok);
        Assert.Equal(code, r.Error!.Code);
    }
}

public class BodyLimitTests
{
    private sealed class Limit : Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;

        public long? MaxRequestBodySize { get; set; } = 65536;
    }

    private static (Shield Shield, IpGuard Guard) Make()
    {
        Harness h = new Harness();
        IpGuard guard = Harness.Guard(h.Bans, h.Clock);
        Shield shield = new Shield(Options.Create(new SiteOptions { Url = "http://site.test" }), Options.Create(new AdminOptions()),
                                   new ClientAddresses(Options.Create(new NetOptions()), NullLogger<ClientAddresses>.Instance), guard);
        return (shield, guard);
    }

    private static DefaultHttpContext Post(string path, long length)
    {
        DefaultHttpContext ctx = new DefaultHttpContext();
        ctx.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>(new Limit());
        ctx.Request.Method = "POST";
        ctx.Request.Path = path;
        ctx.Request.ContentLength = length;
        ctx.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.9");
        ctx.Response.Body = new MemoryStream();
        return ctx;
    }

    [Theory]
    [InlineData("/api/auth/login", true)]
    [InlineData("/api/thing/report", false)]                                 // a board's bug: no point against its owner's home
    public async Task A_body_announced_over_the_limit_is_refused_before_anything_reads_it(string path, bool point)
    {
        (Shield shield, IpGuard guard) = Make();
        DefaultHttpContext ctx = Post(path, 70_000);
        bool reached = false;
        await shield.BadRequests(ctx, () =>
        {
            reached = true;
            return Task.CompletedTask;
        });
        Assert.False(reached);
        Assert.Equal(413, ctx.Response.StatusCode);
        ctx.Response.Body.Position = 0;
        Assert.Contains("\"too_big\"", new StreamReader(ctx.Response.Body).ReadToEnd());
        Assert.Equal(point, guard.Counters().Any(c => c.Address == "203.0.113.9"));
    }

    [Fact]
    public async Task A_body_within_the_limit_goes_on()
    {
        (Shield shield, IpGuard _) = Make();
        DefaultHttpContext ctx = Post("/api/auth/login", 65536);
        bool reached = false;
        await shield.BadRequests(ctx, () =>
        {
            reached = true;
            return Task.CompletedTask;
        });
        Assert.True(reached);
    }
}
