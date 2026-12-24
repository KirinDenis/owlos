namespace Owlos.Application;

/// <summary>catalog/drivers.json as it is written.</summary>
public sealed class DriversFile
{
    public string About { get; init; } = "";
    public required IReadOnlyList<CatalogDriver> Drivers { get; init; }
}
