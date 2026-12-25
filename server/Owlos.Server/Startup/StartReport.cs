using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Infrastructure;
using Owlos.Infrastructure.Data;
using Owlos.Server.Security;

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
        FirmwareOptions firmware = app.Services.GetRequiredService<IOptions<FirmwareOptions>>().Value;

        log.LogInformation("OWLOS on {Urls} (environment {Environment}); site address {Site}; pages {Pages}",
                           string.Join(", ", app.Urls), app.Environment.EnvironmentName, site.Url, site.Web.Length > 0 ? site.Web : "none");
        log.LogInformation("{Database}; mail {Mail}; admin API {Admin}",
                           DatabaseProbe.Describe(db.Connection), mail.IsSmtp ? "smtp " + mail.Host : "log only",
                           admin.Key.Length > 0 ? "on, from " + admin.AllowList() : "off");
        if (!admin.RequireTotp)
        {
            log.LogWarning("WARNING: Admin:RequireTotp=false - admins sign in WITHOUT the authenticator code. A developer's switch only.");
        }

        if (OwnProcess.Problem is not null)
        {
            log.LogWarning("WARNING: the server could not keep its memory to itself ({Why}): a process of its account reads its environment " +
                           "in /proc (README.md 8).", OwnProcess.Problem);
        }

        if (firmware.Sources.Length > 0 && OwnProcess.DiagnosticsOpen())
        {
            log.LogWarning("WARNING: the .NET diagnostics socket is open: a firmware build, a process of the server's account, could read " +
                           "the server's environment through it. Set DOTNET_EnableDiagnostics=0 in the server's service (README.md 8).");
        }
    }
}
