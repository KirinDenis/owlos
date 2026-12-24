using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Server.Security;

/// <summary>
/// The protection middleware (README.md 3), in the order Pipeline.cs puts it:
/// unreadable requests, headers, the IP guard's door, scanners, 404 counting,
/// the admin door, CSRF (Origin of state-changing requests). Every refusal
/// is a point for the IP guard.
/// </summary>
public sealed class Shield
{
    private readonly ClientAddresses _addresses;
    private readonly IpGuard _guard;
    private readonly string? _csp;
    private readonly string[] _origins;
    private readonly AddressList _adminAllow;
    private readonly byte[] _adminKey;

    /// <summary>The boards' own calls (DeviceEndpoints): what goes wrong there is a board's bug, never a point against its owner's home.</summary>
    private static readonly PathString ThingPaths = new PathString("/api/thing");

    public Shield(IOptions<SiteOptions> site, IOptions<AdminOptions> admin, ClientAddresses addresses, IpGuard guard)
    {
        _addresses = addresses;
        _guard = guard;
        _csp = site.Value.Csp.Length > 0 ? site.Value.Csp : null;
        _origins = site.Value.AllowedOrigins();
        _adminKey = Encoding.UTF8.GetBytes(admin.Value.Key);
        _adminAllow = admin.Value.AllowList();
    }

    public IpGuard Guard => _guard;

    /// <summary>
    /// A bad sign of this request, never waited for by the request (IpGuard.Point
    /// throws nothing); the admin's page sees what was asked (method and path, no query) and by what.
    /// </summary>
    public void Point(HttpContext ctx, string sign) =>
        _ = _guard.Point(_addresses.Of(ctx), sign, where: $"{ctx.Request.Method} {ctx.Request.Path}", agent: ctx.Request.Headers.UserAgent.ToString());

    public static Task Refuse(HttpContext ctx, int status, string code, string message)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteAsJsonAsync(new { error = code, message });
    }

    /// <summary>Security headers on every answer; never a stale file while the site is being built.</summary>
    public Task Headers(HttpContext ctx, Func<Task> next)
    {
        bool https = _addresses.IsHttps(ctx);
        ctx.Response.OnStarting(() =>
        {
            IHeaderDictionary h = ctx.Response.Headers;
            h.CacheControl = "no-store";
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "DENY";
            h["Referrer-Policy"] = "same-origin";
            // Web Serial for the site's own pages only: the panel sets a controller up over its USB cable (web/js/usb).
            h["Permissions-Policy"] = "camera=(), geolocation=(), payment=(), usb=(), serial=(self), hid=(), bluetooth=()";
            h["Cross-Origin-Opener-Policy"] = "same-origin";
            h.ContentSecurityPolicy = _csp ?? DefaultCsp;
            if (https)
            {
                h.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
            }

            return Task.CompletedTask;
        });
        return next();
    }

    /// <summary>
    /// The site's own pages and nothing else: scripts, styles and calls to
    /// this site only, pictures also from data: and blob: (a graph saved as a
    /// picture), never in a frame of another site. This site's WebAssembly may
    /// run (wasm-unsafe-eval: a module compiled, never a string run as code):
    /// the screens' twin (docs/ARCHITECTURE.md 11.3).
    /// </summary>
    public const string DefaultCsp =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; " +
        "connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>A blocked address gets nothing but "blocked", and when it ends.</summary>
    public async Task Door(HttpContext ctx, Func<Task> next)
    {
        if (_guard.IsBlocked(_addresses.Of(ctx), out DateTimeOffset until))
        {
            ctx.Response.Headers.RetryAfter = ((int)Math.Ceiling((until - DateTimeOffset.UtcNow).TotalSeconds)).ToString();
            await Refuse(ctx, 403, Errors.Blocked, $"This address is blocked until {until:yyyy-MM-dd HH:mm} UTC.");
            return;
        }

        await next();
    }

    /// <summary>
    /// A 404 is a point, a flood of them a block - except a file the site's
    /// own page asked for (its Referer is this site): that is our bug, not
    /// the visitor's.
    /// </summary>
    public async Task NotFound(HttpContext ctx, Func<Task> next)
    {
        await next();
        if (ctx.Response.StatusCode != 404)
        {
            return;
        }

        string fetchSite = ctx.Request.Headers["Sec-Fetch-Site"].ToString();
        string referer = ctx.Request.Headers.Referer.ToString();
        bool own = fetchSite == "same-origin" || (referer.Length > 0 && Uri.TryCreate(referer, UriKind.Absolute, out Uri? r) &&
                                                 string.Equals(r.Authority, ctx.Request.Host.Value, StringComparison.OrdinalIgnoreCase));
        if (!own && !AskedByTheBrowser(ctx.Request.Path))
        {
            Point(ctx, Sign.NotFound);
        }
    }

    // Scanner paths and scanner tools. The start comes from ViewOwl
    // (ViewOwl.Grabber.WebAPI/Middleware/SecurityMiddleware.cs, 2026-03-24),
    // matched here by whole path segments, not raw prefixes (/.git must not
    // catch /.github), and widened with the probes every public server sees.
    static readonly string[] ProbeSegments =
    [
        ".env", ".git", ".svn", ".hg", ".htaccess", ".htpasswd", ".aws", ".ssh", ".ds_store", ".vscode", ".idea",
        "wp-admin", "wp-login", "wp-content", "wp-includes", "xmlrpc", "phpmyadmin", "pma", "myadmin",
        "cgi-bin", "actuator", "server-status", "hnap1", "boaform", "phpunit", "telescope",
        "solr", "jenkins", "owa", "autodiscover", "ecp",
    ];   // never a word our own files use: no page or script of OWLOS is named so (an API path may hold a person's word: IsProbe)

    static readonly string[] ProbeEndings = [".php", ".asp", ".aspx", ".jsp", ".cgi", ".bak", ".sql", ".old", ".swp", ".tar.gz"];

    static readonly string[] ScannerAgents =
        ["sqlmap", "nikto", "masscan", "zgrab", "nmap", "dirbuster", "gobuster", "wfuzz", "nuclei", "hydra", "metasploit", "feroxbuster", "ffuf"];

    /// <summary>A path only a scanner asks for: no OWLOS file is ever named so.</summary>
    public static bool IsProbe(PathString path)
    {
        string p = (path.Value ?? "").ToLowerInvariant();
        if (p.StartsWith("/.well-known/"))
        {
            return false;
        }

        foreach (string e in ProbeEndings)
        {
            if (p.EndsWith(e))
            {
                return true;
            }
        }

        // Under /api/ a segment can be a person's word - a device called "actuator"
        // (/api/things/{id}/properties/actuator/on): there only the dotted names
        // count, which no id of OWLOS can be (an id has no dot).
        bool api = p.StartsWith("/api/");
        foreach (string seg in p.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string s in ProbeSegments)
            {
                if (api && !s.StartsWith('.'))
                {
                    continue;
                }

                if (seg == s || seg.StartsWith(s + "."))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsScannerAgent(string userAgent)
    {
        string ua = userAgent.ToLowerInvariant();
        foreach (string s in ScannerAgents)
        {
            if (ua.Contains(s))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A scanner's path or a scanner tool's User-Agent: heavy points, and a
    /// plain 404 - the scanner is not told it was seen.
    /// </summary>
    public async Task Probes(HttpContext ctx, Func<Task> next)
    {
        if (IsScannerAgent(ctx.Request.Headers.UserAgent.ToString()))
        {
            Point(ctx, Sign.ScannerAgent);
            ctx.Response.StatusCode = 404;
            return;
        }

        if (IsProbe(ctx.Request.Path))
        {
            Point(ctx, Sign.Probe);
            ctx.Response.StatusCode = 404;
            return;
        }

        await next();
    }

    /// <summary>
    /// Files browsers, phones and crawlers ask for on their own, without a
    /// Referer (a developer's tab asks /favicon.ico on every reload): a
    /// missing one is never the visitor's doing.
    /// </summary>
    public static bool AskedByTheBrowser(PathString path)
    {
        string p = path.Value ?? "";
        return p.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase)
            || p.Equals("/robots.txt", StringComparison.OrdinalIgnoreCase)
            || p.Equals("/sitemap.xml", StringComparison.OrdinalIgnoreCase)
            || p.Equals("/manifest.json", StringComparison.OrdinalIgnoreCase)
            || p.Equals("/site.webmanifest", StringComparison.OrdinalIgnoreCase)
            || p.Equals("/browserconfig.xml", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("/apple-touch-icon", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("/.well-known/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// /admin/*: 404, as if it did not exist, unless the request carries
    /// "Authorization: Bearer Admin:Key" AND comes from Admin:Allow.
    /// No Admin:Key: the admin API is off.
    /// </summary>
    public async Task AdminDoor(HttpContext ctx, Func<Task> next)
    {
        if (!ctx.Request.Path.StartsWithSegments("/admin"))
        {
            await next();
            return;
        }

        string auth = ctx.Request.Headers.Authorization.ToString();
        byte[] key = auth.StartsWith("Bearer ", StringComparison.Ordinal) ? Encoding.UTF8.GetBytes(auth[7..].Trim()) : [];
        bool ok = _adminKey.Length >= 16 && CryptographicOperations.FixedTimeEquals(key, _adminKey) &&
                 _adminAllow.Contains(_addresses.Of(ctx));
        if (!ok)
        {
            // A wrong key is a guessed password (ViewOwl counted none): the
            // answer stays a plain 404, the points do not.
            Point(ctx, Sign.WrongPassword);
            ctx.Response.StatusCode = 404;
            return;
        }

        await next();
    }

    /// <summary>
    /// CSRF (README.md 3): a state-changing request from a browser must come
    /// from this site's own page - its Origin this site or one of
    /// Site:Origins. No Origin: not a browser's fetch (a rig, the console's
    /// curl) - let in, unless the browser says it is cross-site.
    /// </summary>
    public async Task Csrf(HttpContext ctx, Func<Task> next)
    {
        string m = ctx.Request.Method;
        if (HttpMethods.IsGet(m) || HttpMethods.IsHead(m) || HttpMethods.IsOptions(m))
        {
            await next();
            return;
        }

        string origin = ctx.Request.Headers.Origin.ToString().TrimEnd('/');
        bool ok;
        if (origin.Length == 0)
        {
            ok = ctx.Request.Headers["Sec-Fetch-Site"].ToString() != "cross-site";
        }
        else
        {
            string own = $"{(_addresses.IsHttps(ctx) ? "https" : "http")}://{ctx.Request.Host.Value}";
            ok = string.Equals(origin, own, StringComparison.OrdinalIgnoreCase) ||
                 _origins.Any(o => string.Equals(o, origin, StringComparison.OrdinalIgnoreCase));
        }

        if (!ok)
        {
            Point(ctx, Sign.BadOrigin);
            await Refuse(ctx, 403, Errors.BadOrigin, "That request came from another site's page.");
            return;
        }

        await next();
    }

    /// <summary>
    /// A request that could not be read - a body over Kestrel's limit, a body
    /// that is not the call's JSON (a field it does not know, a wrong type, no
    /// body), a value in the address of the wrong kind: its status, short
    /// words, and a point. Not a point when a signed-in thing sent it: that is
    /// its owner's own board with a bug, and the guard would block the owner's
    /// home (ThingAuthHandler).
    /// </summary>
    public async Task BadRequests(HttpContext ctx, Func<Task> next)
    {
        // A body announced over Kestrel's limit is refused here, before anything reads it: read by an
        // endpoint, Kestrel's refusal is taken by ASP.NET for a broken connection, and the 413 goes out empty.
        long? max = ctx.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize;
        if (ctx.Request.ContentLength is long length && max is long limit && length > limit)
        {
            if (!ctx.Request.Path.StartsWithSegments(ThingPaths))
            {
                Point(ctx, Sign.TooBig);
            }

            ctx.Response.Headers.Connection = "close";
            await Refuse(ctx, 413, Errors.TooBig, Words(413));
            return;
        }

        try
        {
            await next();
        }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException e) when (!ctx.Response.HasStarted)
        {
            if (ThingAuthHandler.ThingOf(ctx) is null)
            {
                Point(ctx, e.StatusCode == 413 ? Sign.TooBig : Sign.Malformed);
            }

            ctx.Response.Clear();
            await Refuse(ctx, e.StatusCode, e.StatusCode == 413 ? Errors.TooBig : Errors.BadRequest, Words(e.StatusCode));
        }
    }

    private static string Words(int status) => status switch
    {
        413 => "That request is too big.",
        415 => "This call takes a JSON body (Content-Type: application/json).",
        _ => "That request could not be read: this call takes a JSON object of its own fields, and values of their own kinds.",
    };

    /// <summary>The rate limiter said no: 429, words, a point.</summary>
    public Task Rejected(HttpContext ctx)
    {
        Point(ctx, Sign.RateLimited);
        ctx.Response.Headers.RetryAfter = "60";
        return Refuse(ctx, 429, Errors.RateLimited, "Too many requests. Wait a minute, then try again.");
    }
}
