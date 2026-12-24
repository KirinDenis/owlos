using Microsoft.AspNetCore.Mvc;
using Owlos.Application;
using Owlos.Server.Security;

namespace Owlos.Server.Endpoints;

/// <summary>
/// The displays (docs/ARCHITECTURE.md 8): what each display of a person's
/// controllers shows - a dashboard of theirs, or the clock - at which time
/// zone, how it stands, and the picture it is sent, as a PNG. A person's own
/// session; another person's controller is "not found".
/// </summary>
public static class ScreenEndpoints
{
    public static void Map(WebApplication app)
    {
        RouteGroupBuilder api = app.MapGroup("/api").RequireRateLimiting(RateLimits.Auth).RequireAuthorization();
        api.MapGet("/screens", ListScreens);
        api.MapGet("/screens/zones", Zones);
        api.MapPut("/things/{id:guid}/screens/{device}", SetScreen);
        api.MapGet("/things/{id:guid}/screens/{device}/picture.png", Picture);
    }

    /// <summary>GET /api/screens: every display of my controllers, with what it shows and how it stands.</summary>
    private static async Task<IResult> ListScreens(ListScreens list, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await list.Handle(EndpointHelpers.Me(ctx)));
    }

    /// <summary>GET /api/screens/zones: the time zones this server knows, by their offset, with their offsets in January and July.</summary>
    private static IResult Zones(IClock clock)
    {
        return Results.Json(ScreenZones.All(clock.UtcNow));
    }

    /// <summary>PUT /api/things/{id}/screens/{device} {dashboardId, timeZone}: what it shows (dashboardId null: the clock).</summary>
    private static async Task<IResult> SetScreen(Guid id, string device, [FromBody] ScreenRequest body, SetScreen set, EndpointHelpers api,
                                                 HttpContext ctx)
    {
        return api.Json(ctx, await set.Handle(EndpointHelpers.Me(ctx), id, device, body));
    }

    /// <summary>GET /api/things/{id}/screens/{device}/picture.png: the picture the display is sent (drawn now when none is fresh).</summary>
    private static async Task<IResult> Picture(Guid id, string device, GetScreenPicture get, EndpointHelpers api, HttpContext ctx)
    {
        Result<byte[]> r = await get.Handle(EndpointHelpers.Me(ctx), id, device);
        return api.Answer(ctx, r, png => Results.File(png, "image/png"));
    }
}
