using Microsoft.AspNetCore.Mvc;
using Owlos.Application;
using Owlos.Server.Security;

namespace Owlos.Server.Endpoints;

/// <summary>
/// The displays (docs/ARCHITECTURE.md 8): what each display of a person's
/// controllers shows - a dashboard of theirs, or the clock - at which time
/// zone, how it stands, and the picture it is sent, as a PNG - or, for a
/// firmware that draws the screen itself, the screen as a build holds it, and
/// what the panel's twin draws it from, also with a draft of its dashboard
/// that the screen editor has not saved yet. A person's own session; another
/// person's controller is "not found".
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
        api.MapGet("/things/{id:guid}/screens/{device}/built.bin", Built);
        api.MapGet("/things/{id:guid}/screens/{device}/twin", Twin);
        api.MapPost("/things/{id:guid}/screens/{device}/draft", Draft);
        api.MapGet("/things/{id:guid}/screens/build.h", Header);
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

    /// <summary>GET /api/things/{id}/screens/{device}/built.bin: the display's screen as a firmware holds it - its layout, then its settings now.</summary>
    private static async Task<IResult> Built(Guid id, string device, GetScreenBuild get, EndpointHelpers api, HttpContext ctx)
    {
        Result<byte[]> r = await get.Blob(EndpointHelpers.Me(ctx), id, device);
        return api.Answer(ctx, r, blob => Results.File(blob, "application/octet-stream", device + ".bin"));
    }

    /// <summary>GET /api/things/{id}/screens/{device}/twin: the screen as its controller has it, for the panel's twin (docs/ARCHITECTURE.md 11.3).</summary>
    private static async Task<IResult> Twin(Guid id, string device, GetScreenTwin get, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await get.Handle(EndpointHelpers.Me(ctx), id, device));
    }

    /// <summary>
    /// POST /api/things/{id}/screens/{device}/draft {name, columns, tiles}: the screen with a draft of its dashboard, as its controller would
    /// draw it, for the panel's screen editor (docs/ARCHITECTURE.md 11.4). Nothing is kept.
    /// </summary>
    private static async Task<IResult> Draft(Guid id, string device, [FromBody] DashboardRequest body, DraftScreen draft, EndpointHelpers api,
                                             HttpContext ctx)
    {
        return api.Json(ctx, await draft.Handle(EndpointHelpers.Me(ctx), id, device, body));
    }

    /// <summary>GET /api/things/{id}/screens/build.h: the C header of its displays' screens, for a firmware that draws them itself.</summary>
    private static async Task<IResult> Header(Guid id, GetScreenBuild get, EndpointHelpers api, HttpContext ctx)
    {
        Result<string> r = await get.Header(EndpointHelpers.Me(ctx), id);
        return api.Answer(ctx, r, header => Results.Text(header, "text/x-c; charset=utf-8"));
    }
}
