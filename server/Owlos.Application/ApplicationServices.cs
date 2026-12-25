using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Owlos.Application;

/// <summary>The settings and the services of the use cases, for the DI container (Program.cs calls it).</summary>
public static class ApplicationServices
{
    public static IServiceCollection AddOwlosApplication(this IServiceCollection services, IConfiguration config)
    {
        services.AddSection<SiteOptions>(config, "Site");
        services.AddSingleton<IValidateOptions<SiteOptions>, SiteOptionsCheck>();
        services.AddSection<AccountsOptions>(config, "Accounts");
        services.AddSingleton<IValidateOptions<AccountsOptions>, AccountsOptionsCheck>();
        services.AddSection<AdminOptions>(config, "Admin");
        services.AddSingleton<IValidateOptions<AdminOptions>, AdminOptionsCheck>();
        services.AddSection<PrivacyOptions>(config, "Privacy");
        services.AddSection<GuardOptions>(config, "Guard");
        services.AddSingleton<IValidateOptions<GuardOptions>, GuardOptionsCheck>();
        services.AddSection<NetOptions>(config, "Net");
        services.AddSingleton<IValidateOptions<NetOptions>, NetOptionsCheck>();
        services.AddSection<ThingsOptions>(config, "Things");
        services.AddSection<BoardsOptions>(config, "Boards");
        services.AddSingleton<IValidateOptions<BoardsOptions>, BoardsOptionsCheck>();
        services.AddSection<ScreensOptions>(config, "Screens");
        services.AddSection<FirmwareOptions>(config, "Firmware");
        services.AddSingleton<IValidateOptions<FirmwareOptions>, FirmwareOptionsCheck>();

        services.AddSingleton<EmailKeys>();
        services.AddSingleton<FirmwareSigner>();
        services.AddSingleton<LoginThrottle>();
        services.AddSingleton<Accounts>();
        services.AddSingleton<IpGuard>();
        services.AddSingleton<CleanUp>();
        services.AddSingleton<CheckHealth>();
        services.AddSingleton<LiveHub>();
        services.AddSingleton<SetupLines>();

        // The use cases: each endpoint handler takes the ones it calls as its own parameters.
        services.AddSingleton<Register>();
        services.AddSingleton<VerifyEmail>();
        services.AddSingleton<Login>();
        services.AddSingleton<Authenticate>();
        services.AddSingleton<Logout>();
        services.AddSingleton<LogoutAll>();
        services.AddSingleton<Recover>();
        services.AddSingleton<ResetPassword>();
        services.AddSingleton<GetMe>();
        services.AddSingleton<UpdateMe>();
        services.AddSingleton<ChangePassword>();
        services.AddSingleton<ChangeEmail>();
        services.AddSingleton<ListSessions>();
        services.AddSingleton<EndSession>();
        services.AddSingleton<ExportData>();
        services.AddSingleton<AccountWipe>();
        services.AddSingleton<DeleteAccount>();

        services.AddSingleton<ListUsers>();
        services.AddSingleton<UserCard>();
        services.AddSingleton<BlockUser>();
        services.AddSingleton<UnblockUser>();
        services.AddSingleton<EndUserSessions>();
        services.AddSingleton<MarkVerified>();
        services.AddSingleton<AdminDeleteUser>();
        services.AddSingleton<GetStats>();
        services.AddSingleton<GetProtection>();
        services.AddSingleton<BlockAddress>();
        services.AddSingleton<LiftBlock>();
        services.AddSingleton<ListAdminSessions>();
        services.AddSingleton<EndAdminSession>();
        services.AddSingleton<MakeAdmin>();
        services.AddSingleton<RemoveAdmin>();
        services.AddSingleton<CreateAdmin>();

        services.AddSingleton<EnrolThing>();
        services.AddSingleton<ListThings>();
        services.AddSingleton<GetThing>();
        services.AddSingleton<RenameThing>();
        services.AddSingleton<DeleteThing>();
        services.AddSingleton<NewThingToken>();
        services.AddSingleton<SetProperty>();
        services.AddSingleton<GetReadings>();
        services.AddSingleton<GetSeries>();
        services.AddSingleton<AuthenticateThing>();
        services.AddSingleton<ReportThing>();
        services.AddSingleton<GetCatalog>();
        services.AddSingleton<GetWiring>();
        services.AddSingleton<SetWiring>();
        services.AddSingleton<GetConnection>();
        services.AddSingleton<GetStrips>();
        services.AddSingleton<ListCards>();
        services.AddSingleton<ListDashboards>();
        services.AddSingleton<GetDashboard>();
        services.AddSingleton<AddDashboard>();
        services.AddSingleton<SaveDashboard>();
        services.AddSingleton<DeleteDashboard>();
        services.AddSingleton<ListScreens>();
        services.AddSingleton<SetScreen>();
        services.AddSingleton<GetScreenPicture>();
        services.AddSingleton<GetScreenBuild>();
        services.AddSingleton<GetScreenTwin>();
        services.AddSingleton<DraftScreen>();
        services.AddSingleton<StartBuild>();
        services.AddSingleton<ListBuilds>();
        services.AddSingleton<GetBuild>();
        services.AddSingleton<SendFirmware>();

        // The firmware the server builds (docs/ARCHITECTURE.md 11.4), one at a time; IFirmwareBuilder is Infrastructure's.
        services.AddSingleton<FirmwareQueue>();
        services.AddSingleton<ForgetOldBuilds>();

        // The displays' pictures (docs/ARCHITECTURE.md 8): drawn here, kept in memory; IScreenPainter is Owlos.Render's.
        services.AddSingleton<ScreenFrames>();
        services.AddSingleton<ScreenDrawer>();

        // The controllers' side over UDP (docs/ARCHITECTURE.md 4): the gateway calls these.
        services.AddSingleton<BoardHello>();
        services.AddSingleton<BoardDeclare>();
        services.AddSingleton<BoardReport>();
        services.AddSingleton<BoardPing>();
        services.AddSingleton<BoardGone>();
        services.AddSingleton<BoardWiring>();
        services.AddSingleton<BoardFirmware>();
        return services;
    }
}
