using Owlos.Application;
using Owlos.Infrastructure;

namespace Owlos.Server.Startup;

/// <summary>
/// `dotnet Owlos.Server.dll admin create &lt;email&gt;`: the first admin. An
/// existing account is promoted; otherwise one is made, verified, with a
/// random password. The password (when made), the TOTP secret and its
/// otpauth:// URI are printed ONCE, to this console only - nothing of it goes
/// to the server's log or to the activity log.
/// </summary>
public static class AdminCli
{
    public static bool IsAsked(string[] args) => args.Length >= 2 && args[0] == "admin" && args[1] == "create";

    /// <summary>With the server's own settings and services, without starting the server.</summary>
    public static async Task<int> Run(WebApplication app, string[] args)
    {
        string email = args.Length > 2 ? args[2] : "";
        if (string.IsNullOrWhiteSpace(email))
        {
            Console.Error.WriteLine("Usage: admin create <email>");
            return 2;
        }

        // The database answers and is migrated, as at the server's start.
        foreach (DatabaseStartup start in app.Services.GetServices<IHostedService>().OfType<DatabaseStartup>())
        {
            await start.StartAsync(CancellationToken.None);
        }

        Result<AdminCredentials> r = await app.Services.GetRequiredService<CreateAdmin>().Handle(email);
        Print(r);
        return r.Ok ? 0 : 1;
    }

    private static void Print(Result<AdminCredentials> r)
    {
        if (!r.Ok)
        {
            Console.Error.WriteLine($"admin create: {r.Error!.Code}: {r.Error.Message}");
            return;
        }

        AdminCredentials c = r.Value!;
        Console.WriteLine($"Admin: {c.Email} ({c.UserId})");
        if (c.Password is not null)
        {
            Console.WriteLine($"Password (shown once): {c.Password}");
        }

        Console.WriteLine($"TOTP secret (shown once): {c.Secret}");
        Console.WriteLine($"otpauth URI (shown once): {c.Uri}");
        Console.WriteLine("Put the secret into an authenticator app now; the admin signs in with e-mail, password and its 6-digit code.");
    }
}
