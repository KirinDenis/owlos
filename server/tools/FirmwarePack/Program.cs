using Owlos.Application;
using Owlos.Infrastructure;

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

// The build must be of this chip, and the manifest goes last (FirmwarePacker): a folder of another chip
// would be flashed to the wrong boards, and a folder half copied is never offered to the panel.
string to = Path.Combine(web, "firmware", chip);
FirmwarePacked? packed = FirmwarePacker.Pack(build, chip, known.Title, null, to, out string? why);
if (packed is null)
{
    Console.Error.WriteLine($"{build}: {why}");
    return 1;
}

Console.WriteLine($"firmware/{chip}: {packed.Parts} parts, {packed.Bytes / 1024} KB, version {packed.Version}, for the panel in {to}");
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
