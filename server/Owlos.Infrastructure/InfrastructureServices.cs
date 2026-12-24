using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Infrastructure.Data;

namespace Owlos.Infrastructure;

/// <summary>The settings and the services of the outside world, for the DI container (Program.cs calls it).</summary>
public static class InfrastructureServices
{
    public static IServiceCollection AddOwlosInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddSection<DbOptions>(config, "Db");
        services.AddSection<DataOptions>(config, "Data");
        services.AddSingleton<IValidateOptions<DataOptions>, DataOptionsCheck>();
        services.AddSection<MailOptions>(config, "Mail");
        services.AddSingleton<IValidateOptions<MailOptions>, MailOptionsCheck>();

        // PostgreSQL through EF Core. The stores are singletons, as the use cases are; each call
        // makes a short-lived OwlosDb from the factory, so no context is ever shared between requests.
        services.AddDbContextFactory<OwlosDb>((sp, db) => db.UseNpgsql(sp.GetRequiredService<IOptions<DbOptions>>().Value.Connection));
        // The database answers and is migrated before anything else starts.
        services.AddHostedService<DatabaseStartup>();
        services.AddSingleton<IUsers, EfUsers>();
        services.AddSingleton<ISessions, EfSessions>();
        services.AddSingleton<ITokens, EfTokens>();
        services.AddSingleton<IBans, EfBans>();
        services.AddSingleton<IActivity, EfActivity>();
        services.AddSingleton<ILoginLocks, EfLoginLocks>();
        services.AddSingleton<IThings, EfThings>();
        services.AddSingleton<IReadings, EfReadings>();
        services.AddSingleton<ILinks, EfLinks>();
        services.AddSingleton<IDashboards, EfDashboards>();
        services.AddSingleton<IScreens, EfScreens>();
        services.AddSingleton<IFirmwareBuilds, EfFirmwareBuilds>();
        services.AddSingleton<IFirmwareUpdates, EfFirmwareUpdates>();
        // The controllers' secrets, sealed under a key from the pepper (SealedBoardKeys).
        services.AddSingleton<IBoardKeys, SealedBoardKeys>();
        // The drivers and the chips, beside the server (CatalogFiles): read once, at the first use - the start checks it.
        services.AddSingleton(_ => CatalogFiles.Beside());
        services.AddSingleton<IStoreHealth, EfStoreHealth>();
        // The server's firmware builds (docs/ARCHITECTURE.md 11.4): ESP-IDF through the repository's own build script.
        services.AddSingleton<IFirmwareBuilder, FirmwareBuilder>();
        // The admins' TOTP secrets: sealed around the table (SealedAdminSecrets decorates EfAdminSecrets).
        services.AddSingleton<EfAdminSecrets>();
        services.AddSingleton<IAdminSecrets>(sp => new SealedAdminSecrets(sp.GetRequiredService<EfAdminSecrets>(), sp.GetRequiredService<EmailKeys>()));

        services.AddSingleton<IPasswordHasher, Pbkdf2Hasher>();
        services.AddSingleton<ITotp, Totp>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IRandom, SystemRandom>();

        // The mail: written to files (log), or sent from a background queue (smtp).
        if (config.GetSection("Mail").Get<MailOptions>()?.IsSmtp == true)
        {
            services.AddSingleton<SmtpMailer>();
            services.AddSingleton(sp => new MailOutbox(sp.GetRequiredService<SmtpMailer>(), sp.GetRequiredService<ILogger<MailOutbox>>()));
            services.AddSingleton<IMailer>(sp => sp.GetRequiredService<MailOutbox>());
            services.AddHostedService(sp => sp.GetRequiredService<MailOutbox>());
        }
        else
        {
            services.AddSingleton<IMailer, LogMailer>();
        }

        return services;
    }
}
