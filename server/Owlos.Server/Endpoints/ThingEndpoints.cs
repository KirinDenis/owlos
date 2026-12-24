using Microsoft.AspNetCore.Mvc;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Server.Security;

namespace Owlos.Server.Endpoints;

/// <summary>
/// A person's things (README.md 6) at /api/things*: enrol a board, see what
/// it reports, set what it may be set, read the history of its numbers. A
/// person's own session (SessionAuth); another person's thing is "not found".
/// </summary>
public static class ThingEndpoints
{
    public static void Map(WebApplication app)
    {
        RouteGroupBuilder things = app.MapGroup("/api/things").RequireRateLimiting(RateLimits.Auth).RequireAuthorization();
        things.MapGet("", ListThings);
        things.MapPost("", EnrolThing);
        things.MapGet("/strips", GetStrips);
        things.MapGet("/cards", ListCards);
        things.MapGet("/{id:guid}", GetThing);
        things.MapPatch("/{id:guid}", RenameThing);
        things.MapDelete("/{id:guid}", DeleteThing);
        things.MapPost("/{id:guid}/token", NewThingToken);
        things.MapPut("/{id:guid}/properties/{driver}/{name}", SetProperty);
        things.MapGet("/{id:guid}/readings/{driver}/{name}", GetReadings);
        things.MapGet("/{id:guid}/series", GetSeries);
        things.MapGet("/{id:guid}/wiring", GetWiring);
        things.MapPut("/{id:guid}/wiring", SetWiring);
        things.MapGet("/{id:guid}/links", GetConnection);
    }

    /// <summary>GET /api/things: mine, by name.</summary>
    private static async Task<IResult> ListThings(ListThings listThings, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await listThings.Handle(EndpointHelpers.Me(ctx)));
    }

    /// <summary>POST /api/things {name}: 201, the thing and its token - shown this once.</summary>
    private static async Task<IResult> EnrolThing([FromBody] EnrolRequest body, EnrolThing enrol, EndpointHelpers api, HttpContext ctx)
    {
        Result<ThingWithToken> r = await enrol.Handle(EndpointHelpers.Me(ctx), body, api.Caller(ctx));
        return api.Answer(ctx, r, v => Results.Json(v, statusCode: 201));
    }

    /// <summary>GET /api/things/{id}: the thing and every property it reported.</summary>
    private static async Task<IResult> GetThing(Guid id, GetThing getThing, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await getThing.Handle(EndpointHelpers.Me(ctx), id));
    }

    /// <summary>PATCH /api/things/{id} {name}.</summary>
    private static async Task<IResult> RenameThing(Guid id, [FromBody] RenameThingRequest body, RenameThing rename, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await rename.Handle(EndpointHelpers.Me(ctx), id, body, api.Caller(ctx)));
    }

    /// <summary>DELETE /api/things/{id}: the thing, its properties and history; its token stops working.</summary>
    private static async Task<IResult> DeleteThing(Guid id, DeleteThing delete, EndpointHelpers api, HttpContext ctx)
    {
        Result<Done> r = await delete.Handle(EndpointHelpers.Me(ctx), id, api.Caller(ctx));
        return api.Answer(ctx, r, _ => Results.Json(new StatusAnswer("deleted")));
    }

    /// <summary>POST /api/things/{id}/token: a new token, shown once; the old one stops working now.</summary>
    private static async Task<IResult> NewThingToken(Guid id, NewThingToken newToken, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await newToken.Handle(EndpointHelpers.Me(ctx), id, api.Caller(ctx)));
    }

    /// <summary>PUT /api/things/{id}/properties/{driver}/{name} {value}: a wish the thing takes with its next report.</summary>
    private static async Task<IResult> SetProperty(Guid id, string driver, string name, [FromBody] SetPropertyRequest body, SetProperty set,
                                                   EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await set.Handle(EndpointHelpers.Me(ctx), id, driver, name, body, api.Caller(ctx)));
    }

    /// <summary>GET /api/things/{id}/readings/{driver}/{name}?hours=24: one number's history, oldest first.</summary>
    private static async Task<IResult> GetReadings(Guid id, string driver, string name, int? hours, GetReadings readings, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await readings.Handle(EndpointHelpers.Me(ctx), id, driver, name, hours ?? 24));
    }

    /// <summary>GET /api/things/{id}/series?hours=24&amp;points=48[&amp;driver=x&amp;name=y]: every number of it, or that one, in even steps (average, lowest, highest).</summary>
    private static async Task<IResult> GetSeries(Guid id, int? hours, int? points, string? driver, string? name, GetSeries series, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await series.Handle(EndpointHelpers.Me(ctx), id, hours ?? 24, points ?? 48, driver, name));
    }

    /// <summary>GET /api/things/cards: mine, each with every property it reported.</summary>
    private static async Task<IResult> ListCards(ListCards cards, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await cards.Handle(EndpointHelpers.Me(ctx)));
    }

    /// <summary>GET /api/things/strips?hours=24: each of mine, the times it was online and its restarts - the list's strips.</summary>
    private static async Task<IResult> GetStrips(int? hours, GetStrips strips, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await strips.Handle(EndpointHelpers.Me(ctx), hours ?? 24));
    }

    /// <summary>GET /api/things/{id}/wiring: what is wired to it, what the board runs, the notes on its pins.</summary>
    private static async Task<IResult> GetWiring(Guid id, GetWiring wiring, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await wiring.Handle(EndpointHelpers.Me(ctx), id));
    }

    /// <summary>
    /// PUT /api/things/{id}/wiring {chip, devices}: the whole wiring, kept only
    /// when every device fits the chip; otherwise 400 bad_wiring with each problem.
    /// </summary>
    private static async Task<IResult> SetWiring(Guid id, [FromBody] WiringRequest body, SetWiring set, EndpointHelpers api, HttpContext ctx)
    {
        Result<WiringOutcome> r = await set.Handle(EndpointHelpers.Me(ctx), id, body, api.Caller(ctx));
        return api.Answer(ctx, r, o => o.Wiring is not null
            ? Results.Json(o.Wiring)
            : Results.Json(new WiringRefusedAnswer(Errors.BadWiring, "The wiring does not fit the chip: see each problem.", o.Problems), statusCode: 400));
    }

    /// <summary>GET /api/things/{id}/links?days=7: when it was online, how it dropped and restarted, where it was.</summary>
    private static async Task<IResult> GetConnection(Guid id, int? days, GetConnection connection, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await connection.Handle(EndpointHelpers.Me(ctx), id, days ?? 7));
    }
}
