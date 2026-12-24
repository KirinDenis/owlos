using Microsoft.AspNetCore.Mvc;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Server.Security;

namespace Owlos.Server.Endpoints;

/// <summary>
/// The admin API (README.md 4) at /admin/api/*. Shield.AdminDoor has already
/// answered 404 to anything without the admin key or from an address not in
/// Admin:Allow. Here: an admin session (sign-in with e-mail, password AND a
/// TOTP code; 30 minutes idle, 8 hours at most) in the owl_admin cookie or the
/// X-Admin-Session header. Every action goes to the activity log (the use
/// cases) and to the server's log (LogAction, a filter on the whole group).
/// </summary>
public static class AdminEndpoints
{
    private const string Log = "Owlos.Admin";

    public static void Map(WebApplication app)
    {
        // Every call but sign-in and sign-out needs an admin session: the standard authorization, policy "admin" (SessionAuth).
        RouteGroupBuilder g = app.MapGroup("/admin/api")
            .RequireRateLimiting(RateLimits.Auth)
            .RequireAuthorization(SessionAuth.AdminPolicy)
            .AddEndpointFilter(LogAction);

        g.MapPost("/login", AdminLogin).RequireRateLimiting(RateLimits.Strict).AllowAnonymous();
        g.MapPost("/logout", AdminLogout).AllowAnonymous();
        g.MapGet("/users", ListUsers);
        g.MapGet("/users/{id:guid}", UserCard);
        g.MapPost("/users/{id:guid}/block", BlockUser);
        g.MapPost("/users/{id:guid}/unblock", UnblockUser);
        g.MapPost("/users/{id:guid}/end-sessions", EndUserSessions);
        g.MapPost("/users/{id:guid}/verify", MarkVerified);
        g.MapDelete("/users/{id:guid}", AdminDeleteUser);
        g.MapGet("/stats", GetStats);
        g.MapGet("/protection", GetProtection);
        g.MapPost("/protection/blocks", BlockAddress);
        g.MapDelete("/protection/blocks/{id:guid}", LiftBlock);
        g.MapGet("/admin-sessions", ListAdminSessions);
        g.MapDelete("/admin-sessions/{id:guid}", EndAdminSession);
        g.MapPost("/admins", MakeAdmin);
        g.MapDelete("/admins/{id:guid}", RemoveAdmin);
    }

    /// <summary>Every action of a signed-in admin, as a line in the server's log: who, what, from where.</summary>
    private static async ValueTask<object?> LogAction(EndpointFilterInvocationContext c, EndpointFilterDelegate next)
    {
        HttpContext ctx = c.HttpContext;
        if (SessionAuth.Authed(ctx, SessionKind.Admin) is { } me)
        {
            ILogger log = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(Log);
            string address = ctx.RequestServices.GetRequiredService<EndpointHelpers>().Caller(ctx).Address;
            log.LogInformation("admin: {Name} ({Id}) {Method} {Path} from {Address}", me.User.Name, me.User.Id, ctx.Request.Method, ctx.Request.Path, address);
        }

        return await next(c);
    }

    private static Authed Admin(HttpContext ctx) => EndpointHelpers.Me(ctx, SessionKind.Admin);

    /// <summary>POST /admin/api/login {email, password, totp}: the admin session, as a cookie on /admin and as a token for the header.</summary>
    private static async Task<IResult> AdminLogin([FromBody] LoginRequest body, Login login, EndpointHelpers api, ILoggerFactory logs, HttpContext ctx)
    {
        ILogger log = logs.CreateLogger(Log);
        Caller caller = api.Caller(ctx);
        Result<SignedIn> r = await login.Handle(body, caller, admin: true);
        if (r.Ok)
        {
            log.LogInformation("admin: sign-in of {Name} ({Id}) from {Address}", r.Value!.User.Name, r.Value.User.Id, caller.Address);
        }
        else
        {
            log.LogWarning("admin: sign-in refused ({Code}) from {Address}", r.Error!.Code, caller.Address);
        }

        return api.Answer(ctx, r, s =>
        {
            api.SetCookie(ctx, EndpointHelpers.AdminCookie, s.Token, s.Session, "/admin");
            return Results.Json(new AdminSignedIn(s.Token, s.Session.Expires, (int)Session.AdminIdle.TotalMinutes, Application.GetMe.View(s.User)));
        });
    }

    /// <summary>POST /admin/api/logout.</summary>
    private static async Task<IResult> AdminLogout(Logout logout, EndpointHelpers api, HttpContext ctx)
    {
        await logout.Handle(EndpointHelpers.Token(ctx, SessionKind.Admin), api.Caller(ctx));
        api.ClearCookie(ctx, EndpointHelpers.AdminCookie, "/admin");
        return Results.Json(new StatusAnswer("signed_out"));
    }

    /// <summary>GET /admin/api/users?q=&amp;state=&amp;verified=&amp;active=&amp;limit=&amp;offset= (q with an @: by address).</summary>
    private static async Task<IResult> ListUsers(string? q, string? state, bool? verified, int? active, int? limit, int? offset,
                                                 ListUsers listUsers, EndpointHelpers api, HttpContext ctx)
    {
        UserState? st = state?.ToLowerInvariant() switch
        {
            "active" => UserState.Active,
            "blocked" => UserState.Blocked,
            "deleted" => UserState.Deleted,
            _ => null,
        };
        UserQuery query = new UserQuery(q, st, verified, active, limit ?? 50, offset ?? 0);
        return api.Json(ctx, await listUsers.Handle(Admin(ctx), query, api.Caller(ctx)));
    }

    private static async Task<IResult> UserCard(Guid id, UserCard card, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await card.Handle(Admin(ctx), id, api.Caller(ctx)));
    }

    private static async Task<IResult> BlockUser(Guid id, [FromBody] BlockRequest body, BlockUser block, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await block.Handle(Admin(ctx), id, body, api.Caller(ctx)));
    }

    private static async Task<IResult> UnblockUser(Guid id, UnblockUser unblock, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await unblock.Handle(Admin(ctx), id, api.Caller(ctx)));
    }

    private static async Task<IResult> EndUserSessions(Guid id, EndUserSessions endSessions, EndpointHelpers api, HttpContext ctx)
    {
        Result<int> r = await endSessions.Handle(Admin(ctx), id, api.Caller(ctx));
        return api.Answer(ctx, r, n => Results.Json(new EndedAnswer(n)));
    }

    private static async Task<IResult> MarkVerified(Guid id, MarkVerified markVerified, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await markVerified.Handle(Admin(ctx), id, api.Caller(ctx)));
    }

    private static async Task<IResult> AdminDeleteUser(Guid id, AdminDeleteUser deleteUser, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await deleteUser.Handle(Admin(ctx), id, api.Caller(ctx));
        return api.Answer(ctx, r, _ => Results.Json(new StatusAnswer("deleted")));
    }

    /// <summary>GET /admin/api/stats?days=30: the accounts, the things, registrations and sign-ins per day.</summary>
    private static async Task<IResult> GetStats(int? days, GetStats stats, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await stats.Handle(Admin(ctx), days ?? 30, api.Caller(ctx)));
    }

    private static async Task<IResult> GetProtection(GetProtection protection, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await protection.Handle(Admin(ctx), api.Caller(ctx)));
    }

    private static async Task<IResult> BlockAddress([FromBody] BlockAddressRequest body, BlockAddress blockAddress, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await blockAddress.Handle(Admin(ctx), body, api.Caller(ctx)));
    }

    private static async Task<IResult> LiftBlock(Guid id, LiftBlock lift, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await lift.Handle(Admin(ctx), id, api.Caller(ctx)));
    }

    private static async Task<IResult> ListAdminSessions(ListAdminSessions adminSessions, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await adminSessions.Handle(Admin(ctx), api.Caller(ctx)));
    }

    private static async Task<IResult> EndAdminSession(Guid id, EndAdminSession endAdminSession, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await endAdminSession.Handle(Admin(ctx), id, api.Caller(ctx));
        return api.Answer(ctx, r, _ => Results.Json(new StatusAnswer("ended")));
    }

    /// <summary>POST /admin/api/admins {email, totp}: a new admin; its TOTP secret is shown once.</summary>
    private static async Task<IResult> MakeAdmin([FromBody] MakeAdminRequest body, MakeAdmin makeAdmin, EndpointHelpers api, HttpContext ctx)
    {
        Result<AdminCredentials> r = await makeAdmin.Handle(Admin(ctx), body, api.Caller(ctx));
        return api.Answer(ctx, r, v => Results.Json(new NewAdminAnswer(v.UserId, v.Email, v.Secret, v.Uri,
                                                                       "Shown once: put it into the new admin's authenticator app now.")));
    }

    /// <summary>DELETE /admin/api/admins/{id} {totp}: another admin made a user again (never oneself).</summary>
    private static async Task<IResult> RemoveAdmin(Guid id, [FromBody] TotpRequest body, RemoveAdmin removeAdmin, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await removeAdmin.Handle(Admin(ctx), id, body, api.Caller(ctx)));
    }
}
