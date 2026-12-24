using System.Text.Json;
using Owlos.Application;
using Owlos.FirmwarePack;

// dotnet run --project server/tools/FirmwarePack -- CHIP BUILD-FOLDER [WEB-FOLDER]
// firmware/BUILD.BAT runs it after a build that came right. The web folder is server/web when not given;
// the repository is found from here upwards (the folder with catalog/drivers.json).
if (args.Length < 2)
{
    Console.Error.WriteLine("dotnet run --project server/tools/FirmwarePack -- CHIP BUILD-FOLDER [WEB-FOLDER]");
    return 1;
}

string? root = Root(Directory.GetCurrentDirectory()) ?? Root(args[1]);
if (root is null)
{
    Console.Error.WriteLine("No catalog/drivers.json in this folder or above it: run it from the repository.");
    return 1;
}

string chip = args[0];
string build = Path.GetFullPath(args[1]);
string web = args.Length > 2 ? Path.GetFullPath(args[2]) : Path.Combine(root, "server", "web");

string catalogDir = Path.Combine(root, "catalog");
Catalog catalog = Catalog.Parse(File.ReadAllText(Path.Combine(catalogDir, "chips.json")), File.ReadAllText(Path.Combine(catalogDir, "drivers.json")));
CatalogChip? known = catalog.Chip(chip);
if (known is null || known.Partner)
{
    Console.Error.WriteLine($"{chip}: not a chip of catalog/chips.json that OWLOS runs on");
    return 1;
}

// The build must be of this chip: a folder of another one would be flashed to the wrong boards.
string description = Path.Combine(build, "project_description.json");
string flashArgsFile = Path.Combine(build, "flash_args");
if (!File.Exists(description) || !File.Exists(flashArgsFile))
{
    Console.Error.WriteLine($"{build}: no finished build in it (project_description.json, flash_args)");
    return 1;
}

string target;
string version;
using (JsonDocument d = JsonDocument.Parse(File.ReadAllText(description)))
{
    target = d.RootElement.TryGetProperty("target", out JsonElement t) ? t.GetString() ?? "" : "";
    version = d.RootElement.TryGetProperty("project_version", out JsonElement v) ? v.GetString() ?? "" : "";
}

if (target != chip)
{
    Console.Error.WriteLine($"{build} is a build for {target}, not {chip}");
    return 1;
}

FlashArgs? flash = FlashArgs.Parse(File.ReadAllText(flashArgsFile), out string? why);
if (flash is null)
{
    Console.Error.WriteLine($"{flashArgsFile}: {why}");
    return 1;
}

string to = Path.Combine(web, "firmware", chip);
Directory.CreateDirectory(to);
string manifestFile = Path.Combine(to, "manifest.json");
// The manifest goes first and comes back last: a folder half copied is never offered to the panel.
File.Delete(manifestFile);
foreach (string old in Directory.GetFiles(to, "*.bin"))
{
    File.Delete(old);
}

long bytes = 0;
foreach (FlashPart p in flash.Parts)
{
    string from = Path.Combine(build, p.Path.Replace('/', Path.DirectorySeparatorChar));
    if (!File.Exists(from))
    {
        Console.Error.WriteLine($"{from}: flash_args names it, but it is not there");
        return 1;
    }

    File.Copy(from, Path.Combine(to, Path.GetFileName(p.Path)), overwrite: true);
    bytes += new FileInfo(from).Length;
}

File.WriteAllText(manifestFile, Manifest.Write(chip, known.Title, version, flash));
Console.WriteLine($"firmware/{chip}: {flash.Parts.Count} parts, {bytes / 1024} KB, version {version}, for the panel in {to}");
return 0;

static string? Root(string from)
{
    for (DirectoryInfo? d = new DirectoryInfo(Path.GetFullPath(from)); d is not null; d = d.Parent)
    {
        if (File.Exists(Path.Combine(d.FullName, "catalog", "drivers.json")))
        {
            return d.FullName;
        }
    }

    return null;
}
