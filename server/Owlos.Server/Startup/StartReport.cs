using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Infrastructure;
using Owlos.Infrastructure.Data;

namespace Owlos.Server.Startup;

/// <summary>A few lines in the log once the server listens: where, which settings matter most, and the loud warning.</summary>
public static class StartReport
{
    public static void Log(WebApplication app)
    {
        ILogger log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Owlos.Start");
        SiteOptions site = app.Services.GetRequiredService<IOptions<SiteOptions>>().Value;
        AdminOptions admin = app.Services.GetRequiredService<IOptions<AdminOptions>>().Value;
        MailOptions mail = app.Services.GetRequiredService<IOptions<MailOptions>>().Value;
        DbOptions db = app.Services.GetRequiredService<IOptions<DbOptions>>().Value;

        log.LogInformation("OWLOS on {Urls} (environment {Environment}); site address {Site}; pages {Pages}",
                           string.Join(", ", app.Urls), app.Environment.EnvironmentName, site.Url, site.Web.Length > 0 ? site.Web : "none");
        log.LogInformation("{Database}; mail {Mail}; admin API {Admin}",
                           DatabaseProbe.Describe(db.Connection), mail.IsSmtp ? "smtp " + mail.Host : "log only",
                           admin.Key.Length > 0 ? "on, from " + admin.AllowList() : "off");
        if (!admin.RequireTotp)
        {
            log.LogWarning("WARNING: Admin:RequireTotp=false - admins sign in WITHOUT the authenticator code. A developer's switch only.");
        }
    }
}
