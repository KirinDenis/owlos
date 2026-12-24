using System.ComponentModel.DataAnnotations;

namespace Owlos.Server.Startup;

/// <summary>Limits: requests a minute per client address (RateLimits.cs) - the Options pattern, as in Application's Options.cs.</summary>
public sealed class LimitsOptions
{
    /// <summary>Every request, a thing's reports too.</summary>
    [Range(1, 1_000_000)]
    public int GlobalPerMinute { get; set; } = 1200;

    /// <summary>/api/auth/*, /api/me*, /api/things*, /admin/api/*.</summary>
    [Range(1, 1_000_000)]
    public int AuthPerMinute { get; set; } = 120;

    /// <summary>Sign-in, register, verify, recover, reset, delete.</summary>
    [Range(1, 1_000_000)]
    public int StrictPerMinute { get; set; } = 20;
}
