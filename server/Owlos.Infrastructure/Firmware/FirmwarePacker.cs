using System.Text.Json;
using Owlos.Application;

namespace Owlos.Infrastructure;

/// <summary>
/// Copies a finished ESP-IDF build for the panel to write over USB: the parts its flash_args names, and a
/// manifest.json in ESP Web Tools' shape (Manifest) saying where each goes. The build must be of the chip
/// its project_description.json names: a folder of another chip would be written to the wrong boards.
/// The manifest goes first and comes back last, so a folder half copied is never offered. The server's
/// builds (FirmwareBuilder) and the panel's own firmware (tools/FirmwarePack, server/web/firmware/CHIP/)
/// are copied by it alike.
/// </summary>
public static class FirmwarePacker
{
    /// <summary>
    /// The build folder's parts into the folder to, for the chip of that catalog family. version: what the
    /// manifest says; null takes the build's own (project_description.json). Null with a reason when the
    /// build is not one to copy.
    /// </summary>
    public static FirmwarePacked? Pack(string build, string chip, string family, string? version, string to, out string? why)
    {
        string description = Path.Combine(build, "project_description.json");
        string flashArgsFile = Path.Combine(build, "flash_args");
        if (!File.Exists(description) || !File.Exists(flashArgsFile))
        {
            why = "no finished build in its folder (project_description.json, flash_args)";
            return null;
        }

        string target;
        string own;
        using (JsonDocument d = JsonDocument.Parse(File.ReadAllText(description)))
        {
            target = d.RootElement.TryGetProperty("target", out JsonElement t) ? t.GetString() ?? "" : "";
            own = d.RootElement.TryGetProperty("project_version", out JsonElement v) ? v.GetString() ?? "" : "";
        }

        if (target != chip)
        {
            why = $"a build for {target}, not {chip}";
            return null;
        }

        FlashArgs? flash = FlashArgs.Parse(File.ReadAllText(flashArgsFile), out string? bad);
        if (flash is null)
        {
            why = $"flash_args: {bad}";
            return null;
        }

        foreach (FlashPart p in flash.Parts)
        {
            if (!File.Exists(Path.Combine(build, p.Path.Replace('/', Path.DirectorySeparatorChar))))
            {
                why = $"flash_args names {p.Path}, but it is not there";
                return null;
            }
        }

        Directory.CreateDirectory(to);
        string manifestFile = Path.Combine(to, "manifest.json");
        File.Delete(manifestFile);
        foreach (string old in Directory.GetFiles(to, "*.bin"))
        {
            File.Delete(old);
        }

        long bytes = 0;
        foreach (FlashPart p in flash.Parts)
        {
            string from = Path.Combine(build, p.Path.Replace('/', Path.DirectorySeparatorChar));
            File.Copy(from, Path.Combine(to, Path.GetFileName(p.Path)), overwrite: true);
            bytes += new FileInfo(from).Length;
        }

        string said = version ?? own;
        File.WriteAllText(manifestFile, Manifest.Write(chip, family, said, flash));
        why = null;
        return new FirmwarePacked(flash.Parts.Count, bytes, said);
    }
}
