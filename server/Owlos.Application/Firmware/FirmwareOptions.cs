using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Owlos.Application;

/// <summary>
/// Firmware: the server's own builds of the OWLOS firmware (docs/ARCHITECTURE.md 11.4). Sources is the
/// repository's firmware folder (BUILD.BAT, build.sh): empty, and the server builds none. ESP-IDF 5.5 is
/// the builder's own (Idf, IdfTools). Work holds each chip's build folder, kept between builds so that a
/// change compiles only what changed, and every finished build by its key.
/// </summary>
public sealed class FirmwareOptions
{
    /// <summary>The firmware's sources, an absolute folder with its CMakeLists.txt. Empty: the server builds no firmware.</summary>
    public string Sources { get; set; } = "";

    /// <summary>ESP-IDF's folder (IDF_PATH), absolute. Empty: esp\v5.5\esp-idf in the home folder.</summary>
    public string Idf { get; set; } = "";

    /// <summary>ESP-IDF's tools (IDF_TOOLS_PATH), absolute. Empty: .espressif in the home folder.</summary>
    public string IdfTools { get; set; } = "";

    /// <summary>Where builds are made and kept, an absolute folder. Empty: Data:Dir\firmware.</summary>
    public string Work { get; set; } = "";

    /// <summary>A build that takes longer is stopped, and fails.</summary>
    [Range(1, 240)]
    public int Minutes { get; set; } = 30;

    /// <summary>Builds one person may start in 24 hours. A build of inputs built before costs nothing.</summary>
    [Range(1, 10000)]
    public int PerDay { get; set; } = 20;

    /// <summary>Builds that may wait at once, everyone's.</summary>
    [Range(1, 10000)]
    public int Queue { get; set; } = 20;

    /// <summary>A built firmware, its screens and its log go once no build has started or taken it for this many days (ForgetOldBuilds).</summary>
    [Range(1, 3650)]
    public int KeepDays { get; set; } = 30;
}

public sealed class FirmwareOptionsCheck : IValidateOptions<FirmwareOptions>
{
    public ValidateOptionsResult Validate(string? name, FirmwareOptions o)
    {
        List<string> problems = new List<string>();
        if (o.Sources.Length > 0 && (!Path.IsPathRooted(o.Sources) || !File.Exists(Path.Combine(o.Sources, "CMakeLists.txt"))))
        {
            problems.Add($"Firmware:Sources: '{o.Sources}' is not an absolute folder with the firmware's CMakeLists.txt in it.");
        }

        foreach ((string key, string value) in new[] { ("Idf", o.Idf), ("IdfTools", o.IdfTools), ("Work", o.Work) })
        {
            if (value.Length > 0 && !Path.IsPathRooted(value))
            {
                problems.Add($"Firmware:{key}: '{value}' is not an absolute folder.");
            }
        }

        return problems.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
    }
}
