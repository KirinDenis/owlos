//   RUN.BAT [port]                                     development: the server and the site on localhost, port 8810
//   dotnet Owlos.Server.dll [--Section:Key value]   any setting of appsettings.json from the command line, too
//   dotnet Owlos.Server.dll admin create <email>    the first admin (prints its TOTP secret once)

using Owlos.Application;
using Owlos.Infrastructure;
using Owlos.Render;
using Owlos.Server.Security;
using Owlos.Server.Startup;

namespace Owlos.Server;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        // first of all: on Linux no process of its account reads its environment or memory (README.md 8)
        OwnProcess.KeepToItself();
        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = args,
                // The settings are read beside the program, wherever it is started from.
                ContentRootPath = AppContext.BaseDirectory,
            });

            builder.Services.AddOwlosInfrastructure(builder.Configuration);
            builder.Services.AddOwlosApplication(builder.Configuration);
            builder.Services.AddOwlosRender();
            builder.Services.AddOwlosServer(builder.Configuration);

            WebApplication app = builder.Build();
            if (AdminCli.IsAsked(args))
            {
                return await AdminCli.Run(app, args);
            }

            app.UseOwlosPipeline();
            app.MapOwlos();
            await app.RunAsync();
            return 0;
        }
        catch (Exception e)
        {
            // Wrong settings, a database that does not answer: the start stops, saying why.
            StartFailure.Print(e);
            return 1;
        }
    }
}
