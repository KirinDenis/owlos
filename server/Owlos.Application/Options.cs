using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Owlos.Application;

// The settings the use cases read - the Options pattern: each section of
// appsettings.json is one class here, bound by the framework and checked at
// start (ValidateOnStart). The classes of Infrastructure and Server live in
// their own projects.

public static class OptionsSetup
{
    /// <summary>
    /// One section of the settings as IOptions&lt;T&gt;: a key nobody knows (a typo)
    /// or a value of the wrong type fails, the [Range]/[Required] attributes and
    /// the section's IValidateOptions are checked - all before the server starts.
    /// </summary>
    public static OptionsBuilder<T> AddSection<T>(this IServiceCollection services, IConfiguration config, string section) where T : class
    {
        return services.AddOptions<T>()
            .Bind(config.GetSection(section), binder => binder.ErrorOnUnknownConfiguration = true)
            .ValidateDataAnnotations()
            .ValidateOnStart();
    }

    /// <summary>An address list from the settings, or the problem with it.</summary>
    public static string? CheckAddresses(string key, IEnumerable<string> items)
    {
        try
        {
            _ = new AddressList(string.Join(",", items));
            return null;
        }
        catch (FormatException e)
        {
            return $"{key}: {e.Message}";
        }
    }
}

/// <summary>Site: where the site is and who may call it.</summary>
public sealed class SiteOptions
{
    /// <summary>The site's public address, for the links in mails. Required.</summary>
    public string Url { get; set; } = "";

    /// <summary>Pages of these origins may send POST/PUT/PATCH/DELETE (CSRF, README.md 3). Empty: the origin of Url.</summary>
    public string[] Origins { get; set; } = [];

    /// <summary>The folder of the site's pages, an absolute path. Empty: the server serves no files.</summary>
    public string Web { get; set; } = "";

    /// <summary>A Content-Security-Policy instead of the built-in one.</summary>
    public string Csp { get; set; } = "";

    /// <summary>Origins, or the origin of Url when none are listed.</summary>
    public string[] AllowedOrigins() => Origins.Length > 0
        ? Origins.Select(o => o.Trim().TrimEnd('/')).ToArray()
        : new[] { new Uri(Url).GetLeftPart(UriPartial.Authority) };
}

public sealed class SiteOptionsCheck : IValidateOptions<SiteOptions>
{
    public ValidateOptionsResult Validate(string? name, SiteOptions o)
    {
        List<string> problems = new List<string>();
        if (!Uri.TryCreate(o.Url, UriKind.Absolute, out Uri? url) || (url.Scheme != "http" && url.Scheme != "https"))
        {
            problems.Add("Site:Url: required, an absolute http(s) address (the links in mails point there).");
        }

        foreach (string origin in o.Origins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out _))
            {
                problems.Add($"Site:Origins: '{origin}' is not an absolute address.");
            }
        }

        if (o.Web.Length > 0 && (!Path.IsPathRooted(o.Web) || !File.Exists(Path.Combine(o.Web, "index.html"))))
        {
            problems.Add($"Site:Web: '{o.Web}' is not an absolute folder with an index.html in it.");
        }

        return problems.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
    }
}

/// <summary>Accounts: password hashing and the secret of the e-mail keys.</summary>
public sealed class AccountsOptions
{
    [Range(1000, 10_000_000)]
    public int Iterations { get; set; } = 600_000;

    /// <summary>A secret: base64 of 32+ random bytes. Required. Back it up apart from the database.</summary>
    public string Pepper { get; set; } = "";

    /// <summary>An account whose address was never confirmed is deleted this many days after it was made.</summary>
    [Range(1, 365)]
    public int UnverifiedDays { get; set; } = 7;
}

public sealed class AccountsOptionsCheck : IValidateOptions<AccountsOptions>
{
    public ValidateOptionsResult Validate(string? name, AccountsOptions o)
    {
        if (o.Pepper.Length == 0)
        {
            return ValidateOptionsResult.Fail($"Accounts:Pepper: required - base64 of {EmailKeys.MinPepperBytes}+ random bytes, kept as a secret " +
                "(development: tools\\secrets.ps1 ensure; a server: the environment variable Accounts__Pepper). " +
                "Never a new one for an existing database: no e-mail would find its account.");
        }

        if (EmailKeys.ParsePepper(o.Pepper) is null)
        {
            return ValidateOptionsResult.Fail($"Accounts:Pepper: not base64 of {EmailKeys.MinPepperBytes}+ bytes. Restore it from the backup; a new one would lose every account.");
        }

        return ValidateOptionsResult.Success;
    }
}

/// <summary>Admin: the admin API's key, its addresses, its second factor.</summary>
public sealed class AdminOptions
{
    /// <summary>A secret, 16+ characters. Empty: the admin API is off.</summary>
    public string Key { get; set; } = "";

    /// <summary>Addresses or networks the admin API answers. Empty: 127.0.0.1 and ::1.</summary>
    public string[] Allow { get; set; } = [];

    public bool RequireTotp { get; set; } = true;

    public AddressList AllowList() => new AddressList(string.Join(",", Allow.Length > 0 ? Allow : new[] { "127.0.0.1", "::1" }));
}

public sealed class AdminOptionsCheck : IValidateOptions<AdminOptions>
{
    public ValidateOptionsResult Validate(string? name, AdminOptions o)
    {
        List<string> problems = new List<string>();
        if (o.Key.Length is > 0 and < 16)
        {
            problems.Add("Admin:Key: 16 characters at least (or empty: the admin API off).");
        }

        string? bad = OptionsSetup.CheckAddresses("Admin:Allow", o.Allow);
        if (bad is not null)
        {
            problems.Add(bad);
        }

        return problems.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
    }
}

/// <summary>Privacy: how long an address stays in the activity log.</summary>
public sealed class PrivacyOptions
{
    /// <summary>Addresses in the activity are erased after this many days.</summary>
    [Range(1, 3650)]
    public int KeepDays { get; set; } = 30;

    /// <summary>The activity itself (sign-ins, changes) is erased after this many days.</summary>
    [Range(1, 36_500)]
    public int KeepActivityDays { get; set; } = 365;
}

/// <summary>
/// Guard: the IP guard (README.md 3). Points within WindowMinutes reaching
/// Points -> blocked; each block lasts the next of StepsMinutes, counting the
/// blocks of the last MemoryDays. Allow is never counted, never blocked.
/// </summary>
public sealed class GuardOptions
{
    [Range(1, 1_000_000)]
    public int Points { get; set; } = 20;

    [Range(1, 10_000)]
    public int WindowMinutes { get; set; } = 10;

    /// <summary>Empty: 15, 60, 1440.</summary>
    public int[] StepsMinutes { get; set; } = [];

    [Range(1, 3650)]
    public int MemoryDays { get; set; } = 30;

    /// <summary>Addresses or networks; the machine itself (127.0.0.0/8, ::1) always is.</summary>
    public string[] Allow { get; set; } = [];

    public TimeSpan Window => TimeSpan.FromMinutes(WindowMinutes);

    public TimeSpan[] Steps => (StepsMinutes.Length > 0 ? StepsMinutes : new[] { 15, 60, 1440 }).Select(m => TimeSpan.FromMinutes(m)).ToArray();

    public TimeSpan Memory => TimeSpan.FromDays(MemoryDays);

    // The machine itself is never blocked, whatever the settings say: a request
    // straight from loopback is the server's own tools (Caddy's address is
    // replaced by the client's from X-Forwarded-For). ViewOwl's guard once
    // blocked 127.0.0.1 and took its devices down for eight hours.
    public AddressList AllowList() => new AddressList(string.Join(",", new[] { "127.0.0.0/8", "::1" }.Concat(Allow)));
}

public sealed class GuardOptionsCheck : IValidateOptions<GuardOptions>
{
    public ValidateOptionsResult Validate(string? name, GuardOptions o)
    {
        List<string> problems = new List<string>();
        if (o.StepsMinutes.Any(m => m <= 0))
        {
            problems.Add("Guard:StepsMinutes: every step more than 0 minutes.");
        }

        string? bad = OptionsSetup.CheckAddresses("Guard:Allow", o.Allow);
        if (bad is not null)
        {
            problems.Add(bad);
        }

        return problems.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
    }
}

/// <summary>Net: the proxies in front of the server.</summary>
public sealed class NetOptions
{
    /// <summary>Proxies whose X-Forwarded-For is believed, besides the machine itself (127.0.0.0/8 and ::1 always are).</summary>
    public string[] Proxies { get; set; } = [];

    public AddressList ProxyList() => new AddressList(string.Join(",", new[] { "127.0.0.0/8", "::1" }.Concat(Proxies)));
}

public sealed class NetOptionsCheck : IValidateOptions<NetOptions>
{
    public ValidateOptionsResult Validate(string? name, NetOptions o)
    {
        string? bad = OptionsSetup.CheckAddresses("Net:Proxies", o.Proxies);
        if (bad is not null)
        {
            return ValidateOptionsResult.Fail(bad);
        }

        return ValidateOptionsResult.Success;
    }
}

/// <summary>
/// Things (README.md 6): how often a thing reports, how big a report may be,
/// how long the history is kept, how many things one person may have.
/// </summary>
public sealed class ThingsOptions
{
    /// <summary>The thing is told to report this often (the answer to every report says it).</summary>
    [Range(1, 3600)]
    public int ReportEverySeconds { get; set; } = 10;

    /// <summary>A thing that has not reported for this long is shown offline.</summary>
    [Range(1, 86_400)]
    public int OnlineSeconds { get; set; } = 60;

    /// <summary>Properties one report may carry, and one thing may have.</summary>
    [Range(1, 10_000)]
    public int MaxProperties { get; set; } = 128;

    [Range(1, 100_000)]
    public int MaxThingsPerPerson { get; set; } = 32;

    /// <summary>At most one reading of a property this often goes into the history, however often the thing reports.</summary>
    [Range(1, 86_400)]
    public int ReadingEverySeconds { get; set; } = 60;

    /// <summary>The readings one thing keeps in a day at most: a thing of more numbers than fit at ReadingEverySeconds keeps each less often, never none.</summary>
    [Range(1440, 10_000_000)]
    public int ReadingsPerDay { get; set; } = 30_000;

    /// <summary>The history of numbers (readings) is erased after this many days.</summary>
    [Range(1, 3650)]
    public int KeepReadingsDays { get; set; } = 90;

    /// <summary>The most readings one request for a graph gets back.</summary>
    [Range(10, 1_000_000)]
    public int MaxReadings { get; set; } = 5000;

    public TimeSpan Online => TimeSpan.FromSeconds(OnlineSeconds);

    public TimeSpan ReadingEvery => TimeSpan.FromSeconds(ReadingEverySeconds);

    /// <summary>How often a thing of this many numbers keeps a reading of each: ReadingEvery, or less often when they would not fit in ReadingsPerDay.</summary>
    public TimeSpan ReadingEveryFor(int numbers)
    {
        TimeSpan fit = TimeSpan.FromDays(1) * numbers / ReadingsPerDay;
        return fit > ReadingEvery ? fit : ReadingEvery;
    }
}

/// <summary>
/// The screens the server draws for displays (docs/ARCHITECTURE.md 8): how
/// soon a display is drawn again for a value that changed, and how often for
/// its history (its graphs, its day). A screen that tells the time (a clock,
/// the age of a value whose controller is offline) is drawn again at each new
/// minute too; a picture that came out the same is not sent.
/// </summary>
public sealed class ScreensOptions
{
    /// <summary>The least time between two pictures of one display drawn for its values' news.</summary>
    [Range(1, 3600)]
    public int DrawEverySeconds { get; set; } = 10;

    /// <summary>A display is drawn again this often whatever happens: its graphs move on.</summary>
    [Range(1, 1440)]
    public int GraphEveryMinutes { get; set; } = 5;

    public TimeSpan DrawEvery => TimeSpan.FromSeconds(DrawEverySeconds);
    public TimeSpan GraphEvery => TimeSpan.FromMinutes(GraphEveryMinutes);
}

/// <summary>A start that cannot go on (the database does not answer...): the server stops with this message.</summary>
public sealed class StartRefusedException : Exception
{
    public StartRefusedException(string message)
        : base(message)
    {
    }
}
