namespace Owlos.Application;

/// <summary>A value a driver declares: its name, label, type, unit, access and, for a number a person sets, its ends.</summary>
public sealed class CatalogValue
{
    public required string Name { get; init; }
    public required string Title { get; init; }
    public required string Type { get; init; }
    public string Unit { get; init; } = "";
    public string Access { get; init; } = "read";
    public double? Min { get; init; }
    public double? Max { get; init; }
}
