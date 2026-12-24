using Microsoft.AspNetCore.Mvc;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Server.Security;

namespace Owlos.Server.Endpoints;

/// <summary>
/// The API for people (README.md 5): /api/auth/* and /api/me*. Each route
/// has a handler of its own, named as its use case: the framework binds the
/// body (strict JSON) and hands in the use case; the handler calls it and
/// answers. The use cases hold every rule. Who is signed in is the standard
/// authentication's business (SessionAuth): a route that needs a person says
/// RequireAuthorization, and without a live session the request is answered
/// 401 not_signed_in before it gets here. Errors are {error, message} with a
/// stable code.
/// </summary>
public static class AccountEndpoints
{
    private static readonly StatusAnswer CheckMail = new("check_mail", "Check your mail: if the address can be used, a link is on its way.");

    public static void Map(WebApplication app)
    {
        RouteGroupBuilder auth = app.MapGroup("/api/auth").RequireRateLimiting(RateLimits.Auth);
        auth.MapPost("/register", Register).RequireRateLimiting(RateLimits.Strict);
        auth.MapPost("/verify", VerifyEmail).RequireRateLimiting(RateLimits.Strict);
        auth.MapPost("/login", Login).RequireRateLimiting(RateLimits.Strict);
        auth.MapPost("/logout", Logout);
        auth.MapPost("/logout-all", LogoutAll).RequireAuthorization();
        auth.MapPost("/recover", Recover).RequireRateLimiting(RateLimits.Strict);
        auth.MapPost("/reset", ResetPassword).RequireRateLimiting(RateLimits.Strict);

        RouteGroupBuilder me = app.MapGroup("/api/me").RequireRateLimiting(RateLimits.Auth).RequireAuthorization();
        me.MapGet("", GetMe);
        me.MapPatch("", UpdateMe);
        me.MapPost("/password", ChangePassword).RequireRateLimiting(RateLimits.Strict);
        me.MapPost("/email", ChangeEmail).RequireRateLimiting(RateLimits.Strict);
        me.MapGet("/sessions", ListSessions);
        me.MapDelete("/sessions/{id:guid}", EndSession);
        me.MapGet("/export", ExportData);
        me.MapDelete("", DeleteAccount).RequireRateLimiting(RateLimits.Strict);
    }

    /// <summary>POST /api/auth/register {email, password, name?}: 202 "check your mail", whether or not the address had an account.</summary>
    private static async Task<IResult> Register([FromBody] RegisterRequest body, Register register, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await register.Handle(body, api.Caller(ctx));
        return api.Answer(ctx, r, _ => Results.Json(CheckMail, statusCode: 202));
    }

    /// <summary>POST /api/auth/verify {token}: the address of the mail's link is proven.</summary>
    private static async Task<IResult> VerifyEmail([FromBody] TokenRequest body, VerifyEmail verify, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await verify.Handle(body, api.Caller(ctx));
        return api.Answer(ctx, r, _ => Results.Json(new StatusAnswer("verified")));
    }

    /// <summary>POST /api/auth/login {email, password}: the session cookie, and who I am.</summary>
    private static async Task<IResult> Login([FromBody] LoginRequest body, Login login, EndpointHelpers api, HttpContext ctx)
    {
        Result<SignedIn> r = await login.Handle(body, api.Caller(ctx));
        return api.Answer(ctx, r, s =>
        {
            api.SetCookie(ctx, EndpointHelpers.SessionCookie, s.Token, s.Session);
            return Results.Json(Application.GetMe.View(s.User));
        });
    }

    /// <summary>POST /api/auth/logout: this session ends (signed in or not, the cookie goes).</summary>
    private static async Task<IResult> Logout(Logout logout, EndpointHelpers api, HttpContext ctx)
    {
        await logout.Handle(EndpointHelpers.Token(ctx, SessionKind.User), api.Caller(ctx));
        api.ClearCookie(ctx, EndpointHelpers.SessionCookie);
        return Results.Json(new StatusAnswer("signed_out"));
    }

    /// <summary>POST /api/auth/logout-all: every session of mine ends, this one too.</summary>
    private static async Task<IResult> LogoutAll(LogoutAll logoutAll, EndpointHelpers api, HttpContext ctx)
    {
        Result<int> r = await logoutAll.Handle(EndpointHelpers.Me(ctx), api.Caller(ctx));
        api.ClearCookie(ctx, EndpointHelpers.SessionCookie);
        return api.Answer(ctx, r, n => Results.Json(new SignedOutAnswer("signed_out", n)));
    }

    /// <summary>POST /api/auth/recover {email}: 202 "check your mail" - a reset link, if the address has an account.</summary>
    private static async Task<IResult> Recover([FromBody] RecoverRequest body, Recover recover, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await recover.Handle(body, api.Caller(ctx));
        return api.Answer(ctx, r, _ => Results.Json(CheckMail, statusCode: 202));
    }

    /// <summary>POST /api/auth/reset {token, password}: the new password; every session ends.</summary>
    private static async Task<IResult> ResetPassword([FromBody] ResetRequest body, ResetPassword reset, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await reset.Handle(body, api.Caller(ctx));
        if (r.Ok)
        {
            api.ClearCookie(ctx, EndpointHelpers.SessionCookie);
        }

        return api.Answer(ctx, r, _ => Results.Json(new StatusAnswer("password_set", "The new password is set. Sign in with it.")));
    }

    /// <summary>GET /api/me.</summary>
    private static IResult GetMe(GetMe getMe, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, getMe.Handle(EndpointHelpers.Me(ctx)));
    }

    /// <summary>PATCH /api/me {name?}.</summary>
    private static async Task<IResult> UpdateMe([FromBody] UpdateMeRequest body, UpdateMe updateMe, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await updateMe.Handle(EndpointHelpers.Me(ctx), body, api.Caller(ctx)));
    }

    /// <summary>POST /api/me/password {old, new}.</summary>
    private static async Task<IResult> ChangePassword([FromBody] ChangePasswordRequest body, ChangePassword changePassword, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await changePassword.Handle(EndpointHelpers.Me(ctx), body, api.Caller(ctx));
        return api.Answer(ctx, r, _ => Results.Json(new StatusAnswer("password_changed")));
    }

    /// <summary>POST /api/me/email {old, email, password}: 202 - a link goes to the new address.</summary>
    private static async Task<IResult> ChangeEmail([FromBody] ChangeEmailRequest body, ChangeEmail changeEmail, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await changeEmail.Handle(EndpointHelpers.Me(ctx), body, api.Caller(ctx));
        return api.Answer(ctx, r, _ => Results.Json(CheckMail, statusCode: 202));
    }

    /// <summary>GET /api/me/sessions.</summary>
    private static async Task<IResult> ListSessions(ListSessions listSessions, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await listSessions.Handle(EndpointHelpers.Me(ctx)));
    }

    /// <summary>DELETE /api/me/sessions/{id}.</summary>
    private static async Task<IResult> EndSession(Guid id, EndSession endSession, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await endSession.Handle(EndpointHelpers.Me(ctx), id, api.Caller(ctx));
        return api.Answer(ctx, r, _ => Results.Json(new StatusAnswer("ended")));
    }

    /// <summary>GET /api/me/export: a file of everything the site keeps about me.</summary>
    private static async Task<IResult> ExportData(ExportData export, EndpointHelpers api, HttpContext ctx)
    {
        ctx.Response.Headers.ContentDisposition = "attachment; filename=\"owlos-my-data.json\"";
        return api.Json(ctx, await export.Handle(EndpointHelpers.Me(ctx), api.Caller(ctx)));
    }

    /// <summary>DELETE /api/me {password}: the account, its things and their history are gone.</summary>
    private static async Task<IResult> DeleteAccount([FromBody] DeleteAccountRequest body, DeleteAccount delete, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await delete.Handle(EndpointHelpers.Me(ctx), body, api.Caller(ctx));
        if (r.Ok)
        {
            api.ClearCookie(ctx, EndpointHelpers.SessionCookie);
        }

        return api.Answer(ctx, r, _ => Results.Json(new StatusAnswer("deleted")));
    }
}
