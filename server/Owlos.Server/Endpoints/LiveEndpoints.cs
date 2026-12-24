using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Server.Security;

namespace Owlos.Server.Endpoints;

/// <summary>
/// GET /api/live: the person's news as server-sent events - a value, a
/// controller online or offline, a wiring taken. One event per change, named
/// by its kind, its data a LiveView. A comment line every 20 s keeps proxies
/// from closing the quiet stream; after 5 minutes the server ends it, and the
/// browser's EventSource opens it again - with the sign-in checked again.
/// </summary>
public static class LiveEndpoints
{
    /// <summary>Live pages one person may have open at once.</summary>
    public const int MaxPerPerson = 8;

    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/live", Live).RequireRateLimiting(RateLimits.Auth).RequireAuthorization();
    }

    private static async Task<IResult> Live(LiveHub hub, IOptions<JsonOptions> json, HttpContext ctx)
    {
        Authed me = EndpointHelpers.Me(ctx);
        if (hub.CountOf(me.User.Id) >= MaxPerPerson)
        {
            return EndpointHelpers.Fail(Errors.TooMany, "Too many live pages are open: close one.", 409);
        }

        using LiveSubscription news = hub.Subscribe(me.User.Id);
        using CancellationTokenSource end = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        end.CancelAfter(Longest);
        HttpResponse response = ctx.Response;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        // nginx and its kind would hold the events back to fill a buffer.
        response.Headers["X-Accel-Buffering"] = "no";
        // The browser waits this long before it opens the stream again.
        await response.WriteAsync("retry: 3000\n\n", end.Token);
        await response.Body.FlushAsync(end.Token);
        try
        {
            while (!end.IsCancellationRequested)
            {
                using CancellationTokenSource beat = CancellationTokenSource.CreateLinkedTokenSource(end.Token);
                beat.CancelAfter(Heartbeat);
                bool any;
                try
                {
                    any = await news.Reader.WaitToReadAsync(beat.Token);
                }
                catch (OperationCanceledException) when (!end.IsCancellationRequested)
                {
                    await response.WriteAsync(": quiet\n\n", end.Token);
                    await response.Body.FlushAsync(end.Token);
                    continue;
                }

                if (!any)
                {
                    break;
                }

                while (news.Reader.TryRead(out LiveEvent? e))
                {
                    string data = JsonSerializer.Serialize(LiveView.Of(e), json.Value.SerializerOptions);
                    await response.WriteAsync("event: " + e.Kind + "\ndata: " + data + "\n\n", end.Token);
                }

                await response.Body.FlushAsync(end.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // the page went away, the stream's time is up, or the server stops
        }

        return Results.Empty;
    }
}
