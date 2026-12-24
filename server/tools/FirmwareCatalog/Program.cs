using Owlos.Application;
using Owlos.FirmwareCatalog;

// dotnet run --project server/tools/FirmwareCatalog [repository folder]
// The repository is found from here upwards (the folder with catalog/drivers.json) when not given.
string? root = args.Length > 0 ? args[0] : Root(Directory.GetCurrentDirectory());
if (root is null)
{
    Console.Error.WriteLine("No catalog/drivers.json in this folder or above it: give the repository's folder.");
    return 1;
}

string catalog = Path.Combine(root, "catalog");
Catalog parsed = Catalog.Parse(File.ReadAllText(Path.Combine(catalog, "chips.json")), File.ReadAllText(Path.Combine(catalog, "drivers.json")));
string target = Path.Combine(root, CatalogC.Target);
string made = CatalogC.Generate(parsed);
if (File.Exists(target) && File.ReadAllText(target) == made)
{
    Console.WriteLine($"{CatalogC.Target}: as it was ({parsed.Drivers.Count} drivers)");
    return 0;
}

File.WriteAllText(target, made);
Console.WriteLine($"{CatalogC.Target}: written ({parsed.Drivers.Count} drivers)");
return 0;

static string? Root(string from)
{
    for (DirectoryInfo? d = new DirectoryInfo(from); d is not null; d = d.Parent)
    {
        if (File.Exists(Path.Combine(d.FullName, "catalog", "drivers.json")))
        {
            return d.FullName;
        }
    }

    return null;
}
