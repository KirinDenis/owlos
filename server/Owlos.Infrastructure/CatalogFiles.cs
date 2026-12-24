using Owlos.Application;

namespace Owlos.Infrastructure;

/// <summary>
/// The catalog's two files (catalog/chips.json, drivers.json), copied beside
/// the server when it is built. Read once at start; a catalog that does not
/// hold together stops the start, naming what is wrong.
/// </summary>
public static class CatalogFiles
{
    public const string Folder = "catalog";

    public static Catalog Load(string folder)
    {
        string chips = Path.Combine(folder, "chips.json");
        string drivers = Path.Combine(folder, "drivers.json");
        if (!File.Exists(chips) || !File.Exists(drivers))
        {
            throw new StartRefusedException($"The catalog is not in {folder}: chips.json and drivers.json are built beside the server from the repository's catalog folder.");
        }

        try
        {
            return Catalog.Parse(File.ReadAllText(chips), File.ReadAllText(drivers));
        }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException)
        {
            throw new StartRefusedException("The catalog does not hold together: " + e.Message);
        }
    }

    /// <summary>The catalog beside the running server.</summary>
    public static Catalog Beside() => Load(Path.Combine(AppContext.BaseDirectory, Folder));
}
