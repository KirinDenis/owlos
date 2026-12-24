using Microsoft.AspNetCore.Mvc;
using Owlos.Application;
using Owlos.Server.Security;

namespace Owlos.Server.Endpoints;

/// <summary>
/// A person's dashboards (docs/ARCHITECTURE.md 7) at /api/dashboards*: pages
/// of their own made of tiles. A person's own session; another person's
/// dashboard is "not found".
/// </summary>
public static class DashboardEndpoints
{
    public static void Map(WebApplication app)
    {
        RouteGroupBuilder dashboards = app.MapGroup("/api/dashboards").RequireRateLimiting(RateLimits.Auth).RequireAuthorization();
        dashboards.MapGet("", ListDashboards);
        dashboards.MapPost("", AddDashboard);
        dashboards.MapGet("/{id:guid}", GetDashboard);
        dashboards.MapPut("/{id:guid}", SaveDashboard);
        dashboards.MapDelete("/{id:guid}", DeleteDashboard);
    }

    /// <summary>GET /api/dashboards: mine, by name, each with its tiles.</summary>
    private static async Task<IResult> ListDashboards(ListDashboards list, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await list.Handle(EndpointHelpers.Me(ctx)));
    }

    /// <summary>POST /api/dashboards {name}: 201, the new dashboard (no tiles yet).</summary>
    private static async Task<IResult> AddDashboard([FromBody] NewDashboardRequest body, AddDashboard add, EndpointHelpers api, HttpContext ctx)
    {
        Result<DashboardView> r = await add.Handle(EndpointHelpers.Me(ctx), body);
        return api.Answer(ctx, r, v => Results.Json(v, statusCode: 201));
    }

    /// <summary>GET /api/dashboards/{id}.</summary>
    private static async Task<IResult> GetDashboard(Guid id, GetDashboard get, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await get.Handle(EndpointHelpers.Me(ctx), id));
    }

    /// <summary>PUT /api/dashboards/{id} {name, columns, tiles}: the whole dashboard; 400 bad_dashboard with the first problem.</summary>
    private static async Task<IResult> SaveDashboard(Guid id, [FromBody] DashboardRequest body, SaveDashboard save, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await save.Handle(EndpointHelpers.Me(ctx), id, body));
    }

    /// <summary>DELETE /api/dashboards/{id}.</summary>
    private static async Task<IResult> DeleteDashboard(Guid id, DeleteDashboard delete, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await delete.Handle(EndpointHelpers.Me(ctx), id);
        return api.Answer(ctx, r, _ => Results.Json(new StatusAnswer("deleted")));
    }
}
