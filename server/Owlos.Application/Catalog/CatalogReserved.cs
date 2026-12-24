namespace Owlos.Application;

/// <summary>Pins no device may have, and why ("wired to the flash inside the module").</summary>
public sealed class CatalogReserved
{
    public required string Pins { get; init; }
    public required string Why { get; init; }
}
