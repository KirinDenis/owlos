using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Server.Background;
using Owlos.Server.Endpoints;
using Owlos.Server.Security;

namespace Owlos.Server.Startup;

/// <summary>The settings and the services of the server's own parts, for the DI container (Program.cs calls it).</summary>
public static class ServerServices
{
    public static IServiceCollection AddOwlosServer(this IServiceCollection services, IConfiguration config)
    {
        services.AddSection<LimitsOptions>(config, "Limits");

        // Kestrel's own limits (body, headers, connections) from the standard "Kestrel" section of appsettings.json.
        services.Configure<KestrelServerOptions>(config.GetSection("Kestrel"));
        services.ConfigureHttpJsonOptions(Json);
        // A body that is not the call's JSON throws BadHttpRequestException in every environment;
        // Shield.BadRequests turns it into a short {error, message} (README.md 5).
        services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<LimitsOptions>>((o, limits) => RateLimits.Configure(o, limits.Value));

        services.AddSingleton<ClientAddresses>();
        services.AddSingleton<Shield>();
        services.AddSingleton<EndpointHelpers>();

        // The standard authentication: people's sessions (SessionAuth) and things' tokens (ThingAuth).
        SessionAuth.Add(services);

        // At start, after the database (Infrastructure's DatabaseStartup is registered first): the guard's blocks.
        services.AddHostedService<GuardStartup>();
        services.AddHostedService<Maintenance>();
        // The controllers' UDP gateway (docs/ARCHITECTURE.md 4), after the database.
        services.AddSingleton<Boards.BoardParts>();
        services.AddSingleton<Boards.UdpGateway>();
        services.AddHostedService(sp => sp.GetRequiredService<Boards.UdpGateway>());
        // The displays' pictures (docs/ARCHITECTURE.md 8), for the gateway's sessions to send.
        services.AddSingleton<Boards.ScreenWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<Boards.ScreenWorker>());
        // The firmware the server builds (docs/ARCHITECTURE.md 11.4), one at a time.
        services.AddHostedService<FirmwareWorker>();
        return services;
    }

    /// <summary>
    /// The API's JSON: camelCase names, enums as snake_case words, and strict -
    /// a field the call does not know is refused (400 bad_request), never
    /// silently dropped.
    /// </summary>
    private static void Json(JsonOptions o)
    {
        o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
        o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    }
}
