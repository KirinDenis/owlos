using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Server.Endpoints;

namespace Owlos.Server.Security;

/// <summary>One scheme's handler: the token, the use case, the principal; and the sliding cookie.</summary>
public sealed class SessionAuthHandler
    : AuthenticationHandler<SessionAuthOptions>
{
    private readonly Authenticate _authenticate;
    private readonly EndpointHelpers _api;

    public SessionAuthHandler(IOptionsMonitor<SessionAuthOptions> options, ILoggerFactory logger, UrlEncoder encoder, Authenticate authenticate, EndpointHelpers api)
        : base(options, logger, encoder)
    {
        _authenticate = authenticate;
        _api = api;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        SessionKind kind = Options.Kind;
        string? token = EndpointHelpers.Token(Context, kind);
        if (string.IsNullOrEmpty(token))
        {
            return AuthenticateResult.NoResult();
        }

        Result<Authed> r = await _authenticate.Handle(token, kind);
        if (!r.Ok)
        {
            return AuthenticateResult.NoResult();      // an old or ended session: simply not signed in
        }

        Authed a = r.Value!;
        if (a.Refreshed && kind == SessionKind.User && !Context.Response.HasStarted)
        {
            _api.SetCookie(Context, EndpointHelpers.SessionCookie, token, a.Session);
        }

        SessionAuth.Keep(Context, kind, a);
        return AuthenticateResult.Success(new AuthenticationTicket(SessionAuth.Principal(a, Scheme.Name), Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        Context.Response.HasStarted ? Task.CompletedTask : Shield.Refuse(Context, 401, Errors.NotSignedIn, Fails.NotSignedIn.Message);

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        Context.Response.HasStarted ? Task.CompletedTask : Shield.Refuse(Context, 403, Errors.Forbidden, "That is not for this account.");
}
