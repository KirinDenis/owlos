using Owlos.FirmwareCatalog;

namespace Owlos.Tests;

/// <summary>The firmware's drivers declare what the server's catalog says: owl_catalog.c is the tool's output.</summary>
public class FirmwareCatalogTests
{
    [Fact]
    public void The_firmware_s_catalog_is_made_from_drivers_json()
    {
        string root = Root();
        string file = Path.Combine(root, CatalogC.Target);
        Assert.True(File.Exists(file), $"{CatalogC.Target} is missing: dotnet run --project server/tools/FirmwareCatalog");

        string made = CatalogC.Generate(Harness.Catalog);
        Assert.True(File.ReadAllText(file) == made,
            $"{CatalogC.Target} is not made from catalog/drivers.json as it is now: dotnet run --project server/tools/FirmwareCatalog");
    }

    [Fact]
    public void Every_driver_and_value_of_the_catalog_is_in_the_firmware()
    {
        string made = CatalogC.Generate(Harness.Catalog);
        foreach (Owlos.Application.CatalogDriver d in Harness.Catalog.Drivers)
        {
            Assert.Contains($"{{ \"{d.Id}\", ", made);
            foreach (Owlos.Application.CatalogValue v in d.Values)
            {
                Assert.Contains($"{{ \"{v.Name}\", ", made);
            }
        }
    }

    private static string Root()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "catalog", "drivers.json")) && Directory.Exists(Path.Combine(d.FullName, "firmware")))
            {
                return d.FullName;
            }
        }

        throw new InvalidOperationException("The repository's folder is not above the tests.");
    }
}
