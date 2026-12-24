using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Server.Security;

namespace Owlos.Server.Endpoints;

/// <summary>
/// The firmware the server builds for a person's controller (docs/ARCHITECTURE.md 11.4): POST
/// /api/things/{id}/builds starts a build and GET lists them; GET /api/builds/{id} says how one stands,
/// /log what it says, as server-sent events while it runs, and once it is done /manifest.json and the
/// parts it names, which the panel writes to the controller over USB - or POST /send sends it over the air
/// (docs/PROTOCOL.md 12). A person's own session; another person's build is "not found".
/// </summary>
public static class FirmwareEndpoints
{
    /// <summary>Build logs one person may follow at once.</summary>
    public const int MaxPerPerson = 4;

    /// <summary>The most of a log one event carries.</summary>
    public const int Piece = 64 * 1024;

    /// <summary>How often a log's stream looks for new lines.</summary>
    public static readonly TimeSpan Look = TimeSpan.FromMilliseconds(500);

    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(20);

    /// <summary>A stream ends after this; the browser's EventSource opens it again from where it was (Last-Event-ID).</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(10);

    private static readonly ConcurrentDictionary<Guid, int> Open = new ConcurrentDictionary<Guid, int>();

    public static void Map(WebApplication app)
    {
        RouteGroupBuilder api = app.MapGroup("/api").RequireRateLimiting(RateLimits.Auth).RequireAuthorization();
        api.MapPost("/things/{id:guid}/builds", Start);
        api.MapGet("/things/{id:guid}/builds", List);
        api.MapGet("/builds/{id:guid}", Get);
        api.MapGet("/builds/{id:guid}/log", Log);
        api.MapPost("/builds/{id:guid}/send", Send);
        api.MapGet("/builds/{id:guid}/{file}", File);
    }

    /// <summary>POST /api/things/{id}/builds: a firmware of my controller, with its screens built in.</summary>
    private static async Task<IResult> Start(Guid id, StartBuild start, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await start.Handle(EndpointHelpers.Me(ctx), id));
    }

    /// <summary>GET /api/things/{id}/builds: whether this server builds, and my controller's last builds.</summary>
    private static async Task<IResult> List(Guid id, ListBuilds list, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await list.Handle(EndpointHelpers.Me(ctx), id));
    }

    /// <summary>GET /api/builds/{id}: how my build stands.</summary>
    private static async Task<IResult> Get(Guid id, GetBuild get, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await get.Handle(EndpointHelpers.Me(ctx), id));
    }

    /// <summary>POST /api/builds/{id}/send: my finished build over the air to its controller, once its session can take it.</summary>
    private static async Task<IResult> Send(Guid id, SendFirmware send, EndpointHelpers api, HttpContext ctx)
    {
        return api.Json(ctx, await send.Handle(EndpointHelpers.Me(ctx), id));
    }

    /// <summary>GET /api/builds/{id}/{file}: manifest.json or a part of my finished build.</summary>
    private static async Task<IResult> File(Guid id, string file, GetBuild get, EndpointHelpers api, HttpContext ctx)
    {
        Result<string> r = await get.File(EndpointHelpers.Me(ctx), id, file);
        return api.Answer(ctx, r, path => Results.File(path, file.EndsWith(".json", StringComparison.Ordinal) ? "application/json" : "application/octet-stream"));
    }

    /// <summary>
    /// GET /api/builds/{id}/log: what my build says, as server-sent events - "log", whole lines, each event's
    /// id the byte the next one starts at, and "end" with the build as it ended (a BuildView). A stream
    /// opened again goes on from its Last-Event-ID; one opened on a finished build sends its log and ends.
    /// </summary>
    private static async Task<IResult> Log(Guid id, GetBuild get, EndpointHelpers api, IOptions<JsonOptions> json, HttpContext ctx)
    {
        Authed me = EndpointHelpers.Me(ctx);
        long from = 0;
        if (long.TryParse(ctx.Request.Headers["Last-Event-ID"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out long last))
        {
            from = last;
        }

        Result<(FirmwareBuild Build, BuildLogPart Part)> first = await get.Log(me, id, from, Piece);
        if (!first.Ok)
        {
            return api.Fail(ctx, first.Error!);
        }

        if (Open.AddOrUpdate(me.User.Id, 1, (_, n) => n + 1) > MaxPerPerson)
        {
            Leave(me.User.Id);
            return EndpointHelpers.Fail(Errors.TooMany, "Too many build logs are open: close one.", 409);
        }

        try
        {
            await Stream(ctx, get, me, id, first.Value, json.Value.SerializerOptions);
        }
        finally
        {
            Leave(me.User.Id);
        }

        return Results.Empty;
    }

    private static async Task Stream(HttpContext ctx, GetBuild get, Authed me, Guid id, (FirmwareBuild Build, BuildLogPart Part) first,
                                     JsonSerializerOptions json)
    {
        using CancellationTokenSource end = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        end.CancelAfter(Longest);
        HttpResponse response = ctx.Response;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        // nginx and its kind would hold the events back to fill a buffer.
        response.Headers["X-Accel-Buffering"] = "no";
        try
        {
            await response.WriteAsync("retry: 3000\n\n", end.Token);
            (FirmwareBuild build, BuildLogPart part) = first;
            Stopwatch quiet = Stopwatch.StartNew();
            while (true)
            {
                // the state was read before the log: whatever the build said before it ended is in the log by then
                if (part.Text.Length > 0)
                {
                    await response.WriteAsync(Event("log", part.Text, part.Next), end.Token);
                    quiet.Restart();
                }
                else if (build.Over)
                {
                    string view = JsonSerializer.Serialize(BuildView.Of(build, []), json);
                    await response.WriteAsync(Event("end", view, part.Next), end.Token);
                    await response.Body.FlushAsync(end.Token);
                    return;
                }
                else if (quiet.Elapsed >= Heartbeat)
                {
                    await response.WriteAsync(": quiet\n\n", end.Token);
                    quiet.Restart();
                }

                await response.Body.FlushAsync(end.Token);
                if (part.Text.Length == 0)
                {
                    await Task.Delay(Look, end.Token);
                }

                Result<(FirmwareBuild Build, BuildLogPart Part)> next = await get.Log(me, id, part.Next, Piece);
                if (!next.Ok)
                {
                    return;
                }

                (build, part) = next.Value;
            }
        }
        catch (OperationCanceledException)
        {
            // the page went away, the stream's time is up, or the server stops
        }
    }

    /// <summary>One event: its name, its id, and each line of the text as a data line.</summary>
    private static string Event(string name, string text, long id)
    {
        StringBuilder e = new StringBuilder();
        e.Append("id: ").Append(id.ToString(CultureInfo.InvariantCulture)).Append('\n');
        e.Append("event: ").Append(name).Append('\n');
        string body = text.EndsWith('\n') ? text[..^1] : text;
        foreach (string line in body.Split('\n'))
        {
            e.Append("data: ").Append(line).Append('\n');
        }

        e.Append('\n');
        return e.ToString();
    }

    private static void Leave(Guid person)
    {
        Open.AddOrUpdate(person, 0, (_, n) => n - 1);
        Open.TryRemove(new KeyValuePair<Guid, int>(person, 0));
    }
}
