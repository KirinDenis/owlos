using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Server.Security;

/// <summary>
/// The standard ASP.NET authentication over our own sessions and things'
/// tokens (README.md 2, 6): each AuthenticationHandler reads its token, asks
/// its use case, and turns the answer into a ClaimsPrincipal, so
/// RequireAuthorization and the policies below work as anywhere in ASP.NET.
/// Three schemes:
///   owl        a person's session: the owl_session cookie (the default scheme)
///   owl-admin  an admin's session: the X-Admin-Session header or the owl_admin
///              cookie - only for /admin/api, behind its key and allow-list doors
///   owl-thing  a thing: "Authorization: Bearer &lt;the thing's token&gt;" (ThingAuthHandler)
/// Not signed in: 401 {error: not_signed_in}; signed in but not allowed: 403 {error: forbidden}.
/// </summary>
public static class SessionAuth
{
    public const string Scheme = "owl";
    public const string AdminScheme = "owl-admin";
    public const string ThingScheme = "owl-thing";

    /// <summary>An admin session (TOTP at its sign-in unless Admin:RequireTotp=false) of an admin account.</summary>
    public const string AdminPolicy = "admin";
    /// <summary>A thing, by its token: only /api/thing/*.</summary>
    public const string ThingPolicy = "thing";

    public const string VerifiedClaim = "owl:verified";
    public const string SessionClaim = "owl:session";

    private const string UserItem = "owl.authed";
    private const string AdminItem = "owl.authed.admin";

    public static void Add(IServiceCollection services)
    {
        services.AddAuthentication(o =>
            {
                o.DefaultScheme = Scheme;
                o.DefaultChallengeScheme = Scheme;
                o.DefaultForbidScheme = Scheme;
            })
            .AddScheme<SessionAuthOptions, SessionAuthHandler>(Scheme, o => o.Kind = SessionKind.User)
            .AddScheme<SessionAuthOptions, SessionAuthHandler>(AdminScheme, o => o.Kind = SessionKind.Admin)
            .AddScheme<AuthenticationSchemeOptions, ThingAuthHandler>(ThingScheme, _ => { });
        services.AddAuthorizationBuilder()
            .AddPolicy(AdminPolicy, p => p.AddAuthenticationSchemes(AdminScheme).RequireAuthenticatedUser().RequireRole("admin"))
            .AddPolicy(ThingPolicy, p => p.AddAuthenticationSchemes(ThingScheme).RequireAuthenticatedUser().RequireRole("thing"));
    }

    /// <summary>The principal of a session: who, their role, whether verified - nothing more (and never an address).</summary>
    public static ClaimsPrincipal Principal(Authed a, string scheme)
    {
        User u = a.User;
        List<Claim> claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, u.Id.ToString()),
            new(ClaimTypes.Name, u.Name),
            new(ClaimTypes.Role, u.Role == Role.Admin ? "admin" : "user"),
            new(VerifiedClaim, u.EmailVerified ? "true" : "false"),
            new(SessionClaim, a.Session.Id.ToString()),
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, scheme, ClaimTypes.Name, ClaimTypes.Role));
    }

    /// <summary>The session the handler found for this request (the endpoints' use cases take it).</summary>
    public static Authed? Authed(HttpContext ctx, SessionKind kind = SessionKind.User) =>
        ctx.Items[kind == SessionKind.Admin ? AdminItem : UserItem] as Authed;

    internal static void Keep(HttpContext ctx, SessionKind kind, Authed a) => ctx.Items[kind == SessionKind.Admin ? AdminItem : UserItem] = a;

    /// <summary>The user id of a principal made here; null for anyone else.</summary>
    public static Guid? UserId(ClaimsPrincipal p) =>
        Guid.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out Guid id) ? id : null;

    public static bool IsVerified(ClaimsPrincipal p) => p.HasClaim(VerifiedClaim, "true");
}
