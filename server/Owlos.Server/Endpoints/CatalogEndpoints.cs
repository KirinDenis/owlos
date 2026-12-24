using Owlos.Application;
using Owlos.Server.Security;

namespace Owlos.Server.Endpoints;

/// <summary>GET /api/catalog: the chips and the drivers, for the wiring form (signed in; the same for everyone).</summary>
public static class CatalogEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/catalog", (GetCatalog catalog) => Results.Json(catalog.Handle()))
           .RequireRateLimiting(RateLimits.Auth)
           .RequireAuthorization();
    }
}
