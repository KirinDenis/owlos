using Microsoft.AspNetCore.Mvc;
using Owlos.Application;
using Owlos.Server.Security;

namespace Owlos.Server.Endpoints;

/// <summary>
/// The thing's own side (README.md 6) at /api/thing/*: the board signs in with
/// its token (Authorization: Bearer, ThingAuthHandler) and reports. Only the
/// global rate limit: a house of boards behind one address reports often.
/// </summary>
public static class DeviceEndpoints
{
    public static void Map(WebApplication app)
    {
        RouteGroupBuilder thing = app.MapGroup("/api/thing").RequireAuthorization(SessionAuth.ThingPolicy);
        thing.MapPost("/report", ReportThing);
    }

    /// <summary>POST /api/thing/report {board, firmware, properties}: what the board is now; the answer, what it is still to do.</summary>
    private static async Task<IResult> ReportThing([FromBody] ReportRequest body, ReportThing report, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await report.Handle(EndpointHelpers.ThingOf(ctx), body));
    }
}
