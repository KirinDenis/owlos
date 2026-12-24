using Owlos.Application;

namespace Owlos.Infrastructure;

/// <summary>
/// The catalog's files (catalog/chips.json, drivers.json, boards.json), copied
/// beside the server when it is built. Read once at start; a catalog that does not
/// hold together stops the start, naming what is wrong.
/// </summary>
public static class CatalogFiles
{
    public const string Folder = "catalog";

    public static Catalog Load(string folder)
    {
        string chips = Path.Combine(folder, "chips.json");
        string drivers = Path.Combine(folder, "drivers.json");
        string boards = Path.Combine(folder, "boards.json");
        if (!File.Exists(chips) || !File.Exists(drivers) || !File.Exists(boards))
        {
            throw new StartRefusedException($"The catalog is not in {folder}: chips.json, drivers.json and boards.json are built beside the server from the repository's catalog folder.");
        }

        try
        {
            return Catalog.Parse(File.ReadAllText(chips), File.ReadAllText(drivers), File.ReadAllText(boards));
        }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException)
        {
            throw new StartRefusedException("The catalog does not hold together: " + e.Message);
        }
    }

    /// <summary>The catalog beside the running server.</summary>
    public static Catalog Beside() => Load(Path.Combine(AppContext.BaseDirectory, Folder));
}
