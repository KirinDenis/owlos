using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Owlos.Server.Startup;

namespace Owlos.Server.Security;

/// <summary>
/// The rate limits (README.md 3), per client address, from the Limits section:
/// one for every request (pages, files, sockets), a stricter one for
/// /api/auth/*, /api/me* and /admin/api/*, and the strictest for sign-in,
/// register, recovery, reset and verify. Sliding windows of a minute, no
/// queue: over the limit is 429 at once (and a point for the IP guard).
/// </summary>
public static class RateLimits
{
    public const string Auth = "auth";
    public const string Strict = "strict";

    public static void Configure(RateLimiterOptions o, LimitsOptions limits)
    {
        o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx => RateLimitPartition.GetSlidingWindowLimiter(AddressOf(ctx), _ => Window(limits.GlobalPerMinute)));
        o.AddPolicy(Auth, ctx => RateLimitPartition.GetSlidingWindowLimiter(AddressOf(ctx), _ => Window(limits.AuthPerMinute)));
        o.AddPolicy(Strict, ctx => RateLimitPartition.GetSlidingWindowLimiter(AddressOf(ctx), _ => Window(limits.StrictPerMinute)));
        o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        o.OnRejected = (c, _) => new ValueTask(c.HttpContext.RequestServices.GetRequiredService<Shield>().Rejected(c.HttpContext));
    }

    private static string AddressOf(HttpContext ctx) => ctx.RequestServices.GetRequiredService<ClientAddresses>().Of(ctx);

    private static SlidingWindowRateLimiterOptions Window(int perMinute)
    {
        return new SlidingWindowRateLimiterOptions
        {
            PermitLimit = perMinute,
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 6,
            QueueLimit = 0,
            AutoReplenishment = true,
        };
    }
}
