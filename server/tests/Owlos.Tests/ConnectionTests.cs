using Microsoft.Extensions.Configuration;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Infrastructure;
using Owlos.Render;
using Owlos.Server.Startup;
using Owlos.Server.Endpoints;
using Owlos.Server.Security;

namespace Owlos.Tests;

// README.md 2 (no addresses kept), the settings, and the authentication of people and things (README.md 6).

public class EmailKeyTests
{
    [Fact]
    public void The_key_is_hmac_sha256_of_the_trimmed_small_letter_address()
    {
        EmailKeys keys = Harness.KeysOf(Harness.Pepper);
        Assert.True(keys.TryOf("  Owner@Example.COM ", out byte[]? a));
        Assert.True(keys.TryOf("owner@example.com", out byte[]? b));
        Assert.Equal(a, b);
        Assert.Equal(HMACSHA256.HashData(Harness.Pepper, Encoding.UTF8.GetBytes("owner@example.com")), a);
        Assert.Equal(32, a.Length);
        Assert.True(keys.TryOf("other@example.com", out byte[]? c));
        Assert.NotEqual(a, c);
        Assert.False(keys.TryOf("not an address", out _));
    }

    [Fact]
    public void Another_pepper_gives_another_key_and_a_short_one_is_refused()
    {
        EmailKeys other = Harness.KeysOf(Enumerable.Repeat((byte)7, 32).ToArray());
        Assert.NotEqual(Harness.KeysOf(Harness.Pepper).Of("owner@example.com"), other.Of("owner@example.com"));
        Assert.Throws<ArgumentException>(() => Harness.KeysOf(new byte[16]));
        Assert.Null(EmailKeys.ParsePepper(Convert.ToBase64String(new byte[16])));
        Assert.Null(EmailKeys.ParsePepper("not base64 !"));
        Assert.Equal(32, EmailKeys.ParsePepper(EmailKeys.NewPepper())!.Length);
        Assert.NotEqual(EmailKeys.NewPepper(), EmailKeys.NewPepper());
    }

    [Fact]
    public async Task No_address_is_kept_anywhere_after_the_whole_way_of_an_account()
    {
        Harness h = new Harness();
        (Authed admin, byte[] _) = await h.Admin("boss@example.com");
        (User user, string t) = await h.Person("pilot@example.com");
        Authed me = await h.Authed(t);
        await new ChangeEmail(h.A).Handle(me, new ChangeEmailRequest("pilot@example.com", "second@example.com", Harness.Password), h.Caller);
        await new Recover(h.A).Handle(new RecoverRequest("pilot@example.com"), h.Caller);
        await new ListUsers(h.A).Handle(admin, new UserQuery("pilot@example.com"), h.Caller);
        await new UpdateMe(h.A).Handle(me, new UpdateMeRequest("Captain"), h.Caller);

        string[] typed = ["pilot@example.com", "second@example.com", "boss@example.com", "pilot", "boss"];
        User u = (await h.Users.ById(user.Id))!;
        User a = (await h.Users.ById(admin.User.Id))!;
        foreach (User? x in new[] { u, a })
        {
            Assert.DoesNotContain(typed, s => x.Name.Contains(s, StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(x.EmailKey);
        }

        Assert.All(h.Activity.All, e => Assert.DoesNotContain(typed, s => (e.Detail ?? "").Contains(s, StringComparison.OrdinalIgnoreCase)));
        Assert.Contains(h.Activity.All, e => e.Kind == "admin:users" && e.Detail == "by address");
        // A key for the change, never the address; the mails went to the addresses typed.
        Assert.Contains(h.Mail.Sent, m => m.To == "second@example.com");
        Assert.True(u.HasEmailKey(h.Key("pilot@example.com")));
        UserRow view = (await new UserCard(h.A).Handle(admin, user.Id, h.Caller)).Value!.User;
        Assert.DoesNotContain("@", System.Text.Json.JsonSerializer.Serialize(view));
    }

    [Fact]
    public async Task A_name_never_defaults_to_a_part_of_the_address()
    {
        Harness h = new Harness();
        Assert.True((await h.Register("john.smith@example.com", name: null)).Ok);
        Assert.Equal(User.DefaultName, (await h.UserOf("john.smith@example.com"))!.Name);
    }

    [Fact]
    public async Task The_address_as_a_password_is_refused_even_without_the_address()
    {
        Harness h = new Harness();
        (User _, string t) = await h.Person("pilot.long@example.com");
        Authed me = await h.Authed(t);
        Result<Done> r = await new ChangePassword(h.A).Handle(me, new ChangePasswordRequest(Harness.Password, "Pilot.Long@example.com"), h.Caller);
        Assert.Equal(Errors.WeakPassword, r.Error?.Code);
        await new Recover(h.A).Handle(new RecoverRequest("pilot.long@example.com"), h.Caller);
        Result<Done> reset = await new ResetPassword(h.A).Handle(new ResetRequest(h.LastLink("pilot.long@example.com", "reset"), "pilot.long@example.com"), h.Caller);
        Assert.Equal(Errors.WeakPassword, reset.Error?.Code);
    }

    [Fact]
    public async Task Change_email_needs_the_address_the_account_has_now()
    {
        Harness h = new Harness();
        (User _, string t) = await h.Person();
        Result<Done> r = await new ChangeEmail(h.A).Handle(await h.Authed(t), new ChangeEmailRequest("someone@example.com", "new@example.com", Harness.Password), h.Caller);
        Assert.Equal(Errors.WrongEmail, r.Error?.Code);
        Assert.DoesNotContain(h.Mail.Sent, m => m.To == "new@example.com");
    }

    [Fact]
    public async Task The_admin_finds_an_account_only_by_its_whole_address()
    {
        Harness h = new Harness();
        (Authed admin, byte[] _) = await h.Admin();
        await h.Person();
        Assert.Equal(Errors.BadEmail, (await new ListUsers(h.A).Handle(admin, new UserQuery("owner@"), h.Caller)).Error?.Code);
        Assert.Empty((await new ListUsers(h.A).Handle(admin, new UserQuery("nobody@example.com"), h.Caller)).Value!);
        Assert.Single((await new ListUsers(h.A).Handle(admin, new UserQuery("owner@example.com"), h.Caller)).Value!);
        Assert.Single((await new ListUsers(h.A).Handle(admin, new UserQuery("ada"), h.Caller)).Value!);    // a name, not an address
    }

    [Fact]
    public async Task With_RequireTotp_off_an_admin_signs_in_with_the_password_alone()
    {
        Harness h = new Harness(requireTotp: false);
        AdminCredentials c = (await new CreateAdmin(h.A).Handle("admin@example.com")).Value!;
        Result<SignedIn> s = await h.Login("admin@example.com", c.Password!, admin: true);
        Assert.True(s.Ok, s.Error?.Code);
        Assert.Contains(h.Activity.All, e => e.Kind == Activity.AdminLogin && e.Detail!.Contains("without totp"));
    }
}

public class SettingsTests
{
    private static readonly string Pepper = Convert.ToBase64String(Harness.Pepper);

    /// <summary>The least that starts: the site's address, a data folder, a database and its pepper.</summary>
    private static Dictionary<string, string?> Least()
    {
        return new Dictionary<string, string?>
        {
            ["Site:Url"] = "https://owlos.test",
            ["Data:Dir"] = Path.GetTempPath(),
            ["Db:Connection"] = "Host=localhost;Port=1;Database=x;Username=x;Password=x",
            ["Accounts:Pepper"] = Pepper,
        };
    }

    /// <summary>The server's services on these settings, registered as Program.cs registers them.</summary>
    public static ServiceProvider Services(Dictionary<string, string?> values, string? json = null)
    {
        ConfigurationBuilder builder = new ConfigurationBuilder();
        if (json is not null)
        {
            builder.AddJsonFile(json);
        }

        IConfiguration config = builder.AddInMemoryCollection(values).Build();
        ServiceCollection services = new ServiceCollection();
        services.AddLogging();
        services.AddOwlosInfrastructure(config);
        services.AddOwlosApplication(config);
        services.AddOwlosRender();
        services.AddOwlosServer(config);
        return services.BuildServiceProvider();
    }

    /// <summary>The services on the least settings that start.</summary>
    public static ServiceProvider Services() => Services(Least());

    /// <summary>What the start would say: every problem of the settings (none when they start).</summary>
    private static List<string> Problems(Dictionary<string, string?> values, string? json = null)
    {
        using ServiceProvider sp = Services(values, json);
        try
        {
            sp.GetRequiredService<IStartupValidator>().Validate();
            return new List<string>();
        }
        catch (Exception e)
        {
            return Flatten(e).ToList();
        }
    }

    private static IEnumerable<string> Flatten(Exception e)
    {
        if (e is AggregateException all)
        {
            return all.InnerExceptions.SelectMany(Flatten);
        }

        if (e is OptionsValidationException settings)
        {
            return settings.Failures;
        }

        return new[] { e.Message };
    }

    [Fact]
    public void The_least_settings_start_with_the_defaults()
    {
        Assert.Empty(Problems(Least()));
        using ServiceProvider sp = Services();
        GuardOptions guard = sp.GetRequiredService<IOptions<GuardOptions>>().Value;
        SiteOptions site = sp.GetRequiredService<IOptions<SiteOptions>>().Value;
        Assert.Equal(20, guard.Points);
        Assert.Equal(3, guard.Steps.Length);
        Assert.True(guard.AllowList().Contains("127.0.0.1"));                       // the machine itself, always
        Assert.Equal(new[] { "https://owlos.test" }, site.AllowedOrigins());    // the origin of Site:Url
        Assert.Equal("", site.Web);                                              // no pages unless named
        Assert.True(sp.GetRequiredService<IOptions<AdminOptions>>().Value.AllowList().Contains("127.0.0.1"));
        Assert.Equal(1200, sp.GetRequiredService<IOptions<LimitsOptions>>().Value.GlobalPerMinute);
    }

    [Theory]
    [InlineData("Guard:Treshold", "5", "Treshold")]                          // a typo is not ignored
    [InlineData("Guard:Points", "lots", "Guard")]                            // nor a wrong type
    [InlineData("Guard:Points", "0", "Points")]                              // nor out of range
    [InlineData("Mail:Mode", "fax", "Mail:Mode")]
    [InlineData("Mail:Mode", "smtp", "Mail:Host")]
    [InlineData("Admin:Key", "short", "Admin:Key")]
    [InlineData("Net:Proxies:0", "not an address", "Net:Proxies")]
    [InlineData("Guard:Allow:0", "not an address", "Guard:Allow")]
    [InlineData("Site:Web", "web", "Site:Web")]                              // a relative folder: searched for nowhere
    [InlineData("Data:Dir", "data", "Data:Dir")]
    [InlineData("Site:Url", "", "Site:Url")]
    [InlineData("Db:Connection", "", "Db:Connection")]
    [InlineData("Accounts:Pepper", "", "Accounts:Pepper: required")]
    [InlineData("Accounts:Pepper", "short", "Restore it from the backup")]
    public void A_wrong_setting_stops_the_start_and_is_named(string key, string value, string named)
    {
        Dictionary<string, string?> v = Least();
        v[key] = value;
        Assert.Contains(Problems(v), p => p.Contains(named));
    }

    [Fact]
    public void Every_problem_is_listed_at_once()
    {
        Dictionary<string, string?> v = Least();
        v["Guard:Points"] = "0";
        v["Admin:Key"] = "short";
        v["Site:Url"] = "";
        Assert.True(Problems(v).Count >= 3);
    }

    [Fact]
    public void A_site_folder_must_hold_an_index()
    {
        string dir = Path.Combine(Path.GetTempPath(), "owl-web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Dictionary<string, string?> v = Least();
            v["Site:Web"] = dir;
            Assert.Contains(Problems(v), p => p.Contains("Site:Web"));
            File.WriteAllText(Path.Combine(dir, "index.html"), "<!doctype html>");
            Assert.Empty(Problems(v));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void The_shipped_appsettings_json_reads_clean()
    {
        string file = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Owlos.Server", "appsettings.json"));
        Assert.Empty(Problems(Least(), file));
        using ServiceProvider sp = Services(Least(), file);
        Assert.Equal(600_000, sp.GetRequiredService<IOptions<AccountsOptions>>().Value.Iterations);
    }
}

public class AuthHandlerTests
{
    private static (IServiceProvider Sp, Harness H) Services()
    {
        Harness h = new Harness();
        ClientAddresses addresses = new ClientAddresses(Options.Create(new NetOptions()), NullLogger<ClientAddresses>.Instance);
        Shield shield = new Shield(Options.Create(new SiteOptions { Url = "http://site.test" }),
                                   Options.Create(new AdminOptions()),
                                   addresses,
                                   Harness.Guard(h.Bans, h.Clock));
        ServiceCollection services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new Authenticate(h.A));
        services.AddSingleton(new AuthenticateThing(h.A));
        services.AddSingleton(new EndpointHelpers(addresses, shield));
        SessionAuth.Add(services);
        return (services.BuildServiceProvider(), h);
    }

    private static DefaultHttpContext Request(IServiceProvider sp, string? cookie = null, string? adminHeader = null, string? bearer = null)
    {
        // A scope a request, as the server has: the authentication handlers live (and remember their request) per scope.
        DefaultHttpContext ctx = new DefaultHttpContext { RequestServices = sp.CreateScope().ServiceProvider };
        ctx.Response.Body = new MemoryStream();
        if (cookie is not null)
        {
            ctx.Request.Headers.Cookie = $"{EndpointHelpers.SessionCookie}={cookie}";
        }

        if (adminHeader is not null)
        {
            ctx.Request.Headers[EndpointHelpers.AdminHeader] = adminHeader;
        }

        if (bearer is not null)
        {
            ctx.Request.Headers.Authorization = "Bearer " + bearer;
        }

        return ctx;
    }

    private static string Body(HttpContext ctx)
    {
        ctx.Response.Body.Position = 0;
        return new StreamReader(ctx.Response.Body).ReadToEnd();
    }

    /// <summary>A policy evaluated the way the authorization middleware does: its schemes, then its requirements.</summary>
    private static async Task<PolicyAuthorizationResult> Policy(IServiceProvider sp, HttpContext ctx, string? name)
    {
        IAuthorizationPolicyProvider provider = sp.GetRequiredService<IAuthorizationPolicyProvider>();
        AuthorizationPolicy policy = name is null ? await provider.GetDefaultPolicyAsync() : (await provider.GetPolicyAsync(name))!;
        IPolicyEvaluator evaluator = sp.GetRequiredService<IPolicyEvaluator>();
        ctx.User = (await ctx.AuthenticateAsync()).Principal ?? new ClaimsPrincipal(new ClaimsIdentity());   // what UseAuthentication does
        AuthenticateResult authn = await evaluator.AuthenticateAsync(policy, ctx);
        return await evaluator.AuthorizeAsync(policy, authn, ctx, null);
    }

    [Fact]
    public async Task A_session_cookie_becomes_a_principal_with_id_name_role_verified()
    {
        (IServiceProvider sp, Harness h) = Services();
        (User user, string token) = await h.Person();
        DefaultHttpContext ctx = Request(sp, cookie: token);
        AuthenticateResult r = await ctx.AuthenticateAsync();
        Assert.True(r.Succeeded);
        ClaimsPrincipal p = r.Principal!;
        Assert.Equal(user.Id.ToString(), p.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Equal("Ada", p.Identity!.Name);
        Assert.True(p.IsInRole("user"));
        Assert.False(p.IsInRole("admin"));
        Assert.Equal("true", p.FindFirstValue(SessionAuth.VerifiedClaim));
        Assert.DoesNotContain(p.Claims, c => c.Value.Contains('@'));
        Assert.Same(SessionAuth.Authed(ctx), SessionAuth.Authed(ctx));
        Assert.Equal(user.Id, SessionAuth.Authed(ctx)!.User.Id);
    }

    [Fact]
    public async Task Default_policy_wants_a_person_verified_or_not()
    {
        (IServiceProvider sp, Harness h) = Services();
        Assert.True((await Policy(sp, Request(sp), null)).Challenged);
        Assert.True((await Policy(sp, Request(sp, cookie: "not-a-session-token-at-all"), null)).Challenged);
        await h.Register("fresh@example.com");
        string fresh = (await h.Login("fresh@example.com")).Value!.Token;
        Assert.True((await Policy(sp, Request(sp, cookie: fresh), null)).Succeeded);
        ClaimsPrincipal p = (await Request(sp, cookie: fresh).AuthenticateAsync()).Principal!;
        Assert.False(SessionAuth.IsVerified(p));
    }

    [Fact]
    public async Task A_things_token_signs_in_the_thing_and_nothing_else()
    {
        (IServiceProvider sp, Harness h) = Services();
        (User _, string person) = await h.Person();
        ThingWithToken t = await h.Enrol(await h.Authed(person));
        DefaultHttpContext ctx = Request(sp, bearer: t.Token);
        Assert.True((await Policy(sp, ctx, SessionAuth.ThingPolicy)).Succeeded);
        Assert.Equal(t.Thing.Id, ThingAuthHandler.ThingOf(ctx)!.Id);
        // A thing is no person, and a person's cookie is no thing.
        Assert.True((await Policy(sp, Request(sp, bearer: t.Token), null)).Challenged);
        Assert.True((await Policy(sp, Request(sp, cookie: person), SessionAuth.ThingPolicy)).Challenged);
        Assert.True((await Policy(sp, Request(sp, bearer: person), SessionAuth.ThingPolicy)).Challenged);
    }

    [Fact]
    public async Task A_wrong_things_token_is_401_bad_thing_token()
    {
        (IServiceProvider sp, Harness _) = Services();
        DefaultHttpContext ctx = Request(sp, bearer: "not-the-token-of-any-thing-at-all");
        Assert.True((await Policy(sp, ctx, SessionAuth.ThingPolicy)).Challenged);
        await ctx.ChallengeAsync(SessionAuth.ThingScheme);
        Assert.Equal(401, ctx.Response.StatusCode);
        Assert.Contains("\"bad_thing_token\"", Body(ctx));
    }

    [Fact]
    public async Task The_admin_policy_takes_only_an_admin_session()
    {
        (IServiceProvider sp, Harness h) = Services();
        AdminCredentials c = (await new CreateAdmin(h.A).Handle("admin@example.com")).Value!;
        Result<SignedIn> s = await h.Login("admin@example.com", c.Password!, h.Code(Infrastructure.Totp.FromBase32(c.Secret)), admin: true);
        Assert.True(s.Ok, s.Error?.Code);
        string token = s.Value!.Token;
        (User _, string person) = await h.Person();
        // A person's cookie is no admin session, even sent in the admin header.
        Assert.True((await Policy(sp, Request(sp, cookie: person), SessionAuth.AdminPolicy)).Challenged);
        Assert.True((await Policy(sp, Request(sp, adminHeader: person), SessionAuth.AdminPolicy)).Challenged);
        // An admin session as a person's cookie is not a person's session either (kinds never mix).
        Assert.True((await Policy(sp, Request(sp, cookie: token), null)).Challenged);
        // The admin's session in the header: role admin, the admin's id.
        Assert.True((await Policy(sp, Request(sp, adminHeader: token), SessionAuth.AdminPolicy)).Succeeded);
        ClaimsPrincipal p = (await Request(sp, adminHeader: token).AuthenticateAsync(SessionAuth.AdminScheme)).Principal!;
        Assert.True(p.IsInRole("admin"));
        Assert.Equal(c.UserId, SessionAuth.UserId(p));
    }

    [Fact]
    public async Task Not_signed_in_is_401_not_signed_in_as_before()
    {
        (IServiceProvider sp, Harness _) = Services();
        DefaultHttpContext ctx = Request(sp);
        await ctx.ChallengeAsync();
        Assert.Equal(401, ctx.Response.StatusCode);
        Assert.Contains("\"not_signed_in\"", Body(ctx));
        DefaultHttpContext f = Request(sp);
        await f.ForbidAsync();
        Assert.Equal(403, f.Response.StatusCode);
    }
}

