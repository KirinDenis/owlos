using Owlos.Application;
using Owlos.Domain;
using Owlos.Server.Security;

namespace Owlos.Server.Endpoints;

/// <summary>
/// What the endpoints share: turning a use case's Result into an answer
/// with a stable error code, the session cookies, who is asking - and the
/// IP guard's points for wrong passwords. Reading a body is the framework's
/// own binding (strict JSON, ServerServices.Json); a body it cannot read
/// never reaches an endpoint (Shield.BadRequests).
/// </summary>
public sealed class EndpointHelpers
{
    private readonly ClientAddresses _addresses;
    private readonly Shield _shield;

    public EndpointHelpers(ClientAddresses addresses, Shield shield)
    {
        _addresses = addresses;
        _shield = shield;
    }

    public const string SessionCookie = "owl_session";
    public const string AdminCookie = "owl_admin";
    public const string AdminHeader = "X-Admin-Session";

    public Caller Caller(HttpContext ctx) =>
        new(_addresses.Of(ctx), Accounts.Trim(ctx.Request.Headers.UserAgent.ToString(), 160));

    public static IResult Fail(string code, string message, int status) => Results.Json(new ErrorAnswer(code, message), statusCode: status);

    /// <summary>The HTTP status of each error code.</summary>
    public static int Status(string code) => code switch
    {
        Errors.BadPassword or Errors.NotSignedIn or Errors.TotpRequired or Errors.BadTotp or Errors.BadThingToken => 401,
        Errors.Blocked or Errors.NotVerified or Errors.Forbidden or Errors.BadOrigin => 403,
        Errors.NotFound => 404,
        Errors.Conflict or Errors.ReadOnly or Errors.TooMany => 409,
        Errors.TooBig => 413,
        Errors.Locked => 423,
        Errors.RateLimited => 429,
        Errors.NoDatabase or Errors.NoBuilds => 503,
        _ => 400,
    };

    /// <summary>A refusal as an answer; wrong passwords and codes are points for the IP guard.</summary>
    public IResult Fail(HttpContext ctx, Error e)
    {
        if (e.Code is Errors.BadPassword or Errors.Locked or Errors.BadTotp)
        {
            _shield.Point(ctx, Sign.WrongPassword);
        }

        if (e.RetryAfter is { } wait)
        {
            ctx.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString();
        }

        return Fail(e.Code, e.Message, Status(e.Code));
    }

    public IResult Answer<T>(HttpContext ctx, Result<T> r, Func<T, IResult> ok) => r.Ok ? ok(r.Value!) : Fail(ctx, r.Error!);

    /// <summary>The value as JSON, or the refusal: the answer of most calls.</summary>
    public IResult Json<T>(HttpContext ctx, Result<T> r) => Answer(ctx, r, v => Results.Json(v));

    public void SetCookie(HttpContext ctx, string name, string token, Session s, string path = "/") =>
        ctx.Response.Cookies.Append(name, token, new CookieOptions
        {
            HttpOnly = true, Secure = _addresses.IsHttps(ctx), SameSite = SameSiteMode.Lax, Path = path,
            // An admin's cookie lives as long as the browser; the session itself ends after 30 idle minutes.
            Expires = s.Kind == SessionKind.User ? s.Expires : null, IsEssential = true,
        });

    public void ClearCookie(HttpContext ctx, string name, string path = "/") =>
        ctx.Response.Cookies.Delete(name, new CookieOptions { Path = path, HttpOnly = true, Secure = _addresses.IsHttps(ctx), SameSite = SameSiteMode.Lax });

    public static string? Token(HttpContext ctx, SessionKind kind) => kind == SessionKind.Admin
        ? (ctx.Request.Headers[AdminHeader].ToString() is { Length: > 0 } h ? h : ctx.Request.Cookies[AdminCookie])
        : ctx.Request.Cookies[SessionCookie];

    /// <summary>
    /// The signed-in person of an endpoint that requires authorization: the
    /// authentication handler (SessionAuth) found the session and slid the
    /// cookie on; without one the request never reached the endpoint.
    /// </summary>
    public static Authed Me(HttpContext ctx, SessionKind kind = SessionKind.User) =>
        SessionAuth.Authed(ctx, kind) ?? throw new InvalidOperationException("an endpoint without RequireAuthorization asked who is signed in");

    /// <summary>The signed-in thing of /api/thing/* (ThingAuthHandler); without one the request never reached the endpoint.</summary>
    public static Thing ThingOf(HttpContext ctx) =>
        ThingAuthHandler.ThingOf(ctx) ?? throw new InvalidOperationException("a thing endpoint without the thing policy asked which thing it is");
}
