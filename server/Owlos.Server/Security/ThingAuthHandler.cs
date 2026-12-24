using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Server.Endpoints;

namespace Owlos.Server.Security;

/// <summary>
/// A thing's sign-in (README.md 6): "Authorization: Bearer &lt;token&gt;" on
/// /api/thing/*, asked of the AuthenticateThing use case. A wrong token is
/// NOT a point for the IP guard: a board left with an old token reports every
/// few seconds from its owner's home, and the guard would block the owner too.
/// A token is 32 random bytes; guessing one is out of reach anyway.
/// </summary>
public sealed class ThingAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private const string ThingItem = "owl.thing";
    private const string ErrorItem = "owl.thing.error";

    private readonly AuthenticateThing _authenticate;

    public ThingAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, AuthenticateThing authenticate)
        : base(options, logger, encoder)
    {
        _authenticate = authenticate;
    }

    /// <summary>The thing this request signed in as; null outside /api/thing/*.</summary>
    public static Thing? ThingOf(HttpContext ctx) => ctx.Items[ThingItem] as Thing;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string auth = Request.Headers.Authorization.ToString();
        if (!auth.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            return AuthenticateResult.NoResult();
        }

        Result<Thing> r = await _authenticate.Handle(auth[7..].Trim());
        if (!r.Ok)
        {
            Context.Items[ErrorItem] = r.Error;
            return AuthenticateResult.NoResult();
        }

        Thing t = r.Value!;
        Context.Items[ThingItem] = t;
        List<Claim> claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, t.Id.ToString()),
            new(ClaimTypes.Name, t.Name),
            new(ClaimTypes.Role, "thing"),
        };
        ClaimsPrincipal principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name, ClaimTypes.Name, ClaimTypes.Role));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    /// <summary>No token, a wrong one, or a thing of a blocked account: said as such.</summary>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (Context.Response.HasStarted)
        {
            return Task.CompletedTask;
        }

        Error e = Context.Items[ErrorItem] as Error ?? AuthenticateThing.BadToken;
        return Shield.Refuse(Context, EndpointHelpers.Status(e.Code), e.Code, e.Message);
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        Context.Response.HasStarted ? Task.CompletedTask : Shield.Refuse(Context, 403, Errors.Forbidden, "That is not for a thing.");
}
