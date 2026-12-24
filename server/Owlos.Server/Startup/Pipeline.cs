using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Server.Endpoints;
using Owlos.Server.Security;

namespace Owlos.Server.Startup;

/// <summary>The request pipeline and the routes (Program.cs calls them).</summary>
public static class Pipeline
{
    /// <summary>Protection first (README.md 3), in this order; then the site's pages; then who asks.</summary>
    public static WebApplication UseOwlosPipeline(this WebApplication app)
    {
        Shield shield = app.Services.GetRequiredService<Shield>();
        app.Use((ctx, next) => shield.BadRequests(ctx, () => next()));
        app.Use((ctx, next) => shield.Headers(ctx, () => next()));
        app.Use((ctx, next) => shield.Door(ctx, () => next()));
        app.Use((ctx, next) => shield.Probes(ctx, () => next()));
        app.Use((ctx, next) => shield.NotFound(ctx, () => next()));
        app.Use((ctx, next) => shield.AdminDoor(ctx, () => next()));
        app.Use((ctx, next) => shield.Csrf(ctx, () => next()));
        app.UseRouting();
        app.UseRateLimiter();
        app.UseSitePages();
        // After the pages: a page or a picture never costs a session lookup.
        app.UseAuthentication();
        app.UseAuthorization();
        return app;
    }

    /// <summary>The site's pages - only when Site:Web names their folder (development); on a server the site lives apart.</summary>
    private static void UseSitePages(this WebApplication app)
    {
        string web = app.Services.GetRequiredService<IOptions<SiteOptions>>().Value.Web;
        if (web.Length == 0)
        {
            return;
        }

        PhysicalFileProvider files = new PhysicalFileProvider(web);
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
    }

    /// <summary>Every route of README.md 5 and 6.</summary>
    public static WebApplication MapOwlos(this WebApplication app)
    {
        app.MapGet("/health", Health);
        AccountEndpoints.Map(app);
        ThingEndpoints.Map(app);
        DashboardEndpoints.Map(app);
        ScreenEndpoints.Map(app);
        FirmwareEndpoints.Map(app);
        DeviceEndpoints.Map(app);
        CatalogEndpoints.Map(app);
        LiveEndpoints.Map(app);
        AdminEndpoints.Map(app);

        app.Lifetime.ApplicationStarted.Register(() => StartReport.Log(app));
        return app;
    }

    /// <summary>GET /health, for a monitor: up, the database answering - 503 when it does not.</summary>
    private static async Task<IResult> Health(CheckHealth health)
    {
        HealthView h = await health.Handle();
        return Results.Json(h, statusCode: h.Status == "ok" ? 200 : 503);
    }
}
