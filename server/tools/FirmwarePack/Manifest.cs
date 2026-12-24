using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Owlos.FirmwarePack;

/// <summary>
/// The manifest.json the panel reads before it flashes a board: ESP Web Tools' own shape (name, version,
/// builds with a chipFamily and parts, each a file and its address), so either flasher takes it, and the
/// chip's catalog id and the flash settings beside them. The parts are named by their file names alone:
/// they sit next to it.
/// </summary>
public static class Manifest
{
    public static string Write(string chip, string family, string version, FlashArgs args)
    {
        JsonArray parts = new JsonArray();
        foreach (FlashPart p in args.Parts)
        {
            parts.Add(new JsonObject
            {
                ["path"] = Path.GetFileName(p.Path),
                ["offset"] = p.Offset,
            });
        }

        JsonObject manifest = new JsonObject
        {
            ["name"] = $"OWLOS for the {family}",
            ["version"] = version,
            ["chip"] = chip,
            ["flash"] = new JsonObject
            {
                ["mode"] = args.Mode,
                ["freq"] = args.Freq,
                ["size"] = args.Size,
            },
            ["new_install_prompt_erase"] = true,
            ["builds"] = new JsonArray
            {
                new JsonObject
                {
                    ["chipFamily"] = family,
                    ["parts"] = parts,
                },
            },
        };
        JsonSerializerOptions options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        return manifest.ToJsonString(options) + "\n";
    }
}
