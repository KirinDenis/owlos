using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Owlos.Infrastructure;

// The settings of the outside world (the Options pattern, as in Application's Options.cs).

/// <summary>Db: the PostgreSQL connection. A secret. Required.</summary>
public sealed class DbOptions
{
    [Required(ErrorMessage = "Db:Connection: required - the PostgreSQL connection (development: DB.BAT start writes it into the user-secrets).")]
    public string Connection { get; set; } = "";
}

/// <summary>Data: where the server keeps its files (Data:Dir\mail\ of the log mailer).</summary>
public sealed class DataOptions
{
    public string Dir { get; set; } = "";
}

public sealed class DataOptionsCheck : IValidateOptions<DataOptions>
{
    public ValidateOptionsResult Validate(string? name, DataOptions o) => Path.IsPathRooted(o.Dir)
        ? ValidateOptionsResult.Success
        : ValidateOptionsResult.Fail("Data:Dir: required, an absolute folder.");
}

/// <summary>Mail: log (written to Data:Dir\mail) or smtp.</summary>
public sealed class MailOptions
{
    public string Mode { get; set; } = "log";

    public string Host { get; set; } = "";

    [Range(1, 65535)]
    public int Port { get; set; } = 587;

    public string User { get; set; } = "";

    /// <summary>A secret.</summary>
    public string Password { get; set; } = "";

    public string From { get; set; } = "OWLOS <noreply@localhost>";

    /// <summary>STARTTLS.</summary>
    public bool Ssl { get; set; } = true;

    [Range(1, 300)]
    public int TimeoutSeconds { get; set; } = 20;

    public bool IsSmtp => Mode.Equals("smtp", StringComparison.OrdinalIgnoreCase);
}

public sealed class MailOptionsCheck : IValidateOptions<MailOptions>
{
    public ValidateOptionsResult Validate(string? name, MailOptions o)
    {
        if (!o.Mode.Equals("log", StringComparison.OrdinalIgnoreCase) && !o.IsSmtp)
        {
            return ValidateOptionsResult.Fail("Mail:Mode: log or smtp.");
        }

        if (o.IsSmtp && o.Host.Length == 0)
        {
            return ValidateOptionsResult.Fail("Mail:Host: required with Mail:Mode smtp.");
        }

        return ValidateOptionsResult.Success;
    }
}
