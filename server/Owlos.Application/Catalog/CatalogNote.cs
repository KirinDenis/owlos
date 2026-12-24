namespace Owlos.Application;

/// <summary>A catch of some pins: allowed, and said next to the pin (a strapping pin, the serial console's pins).</summary>
public sealed class CatalogNote
{
    public required string Pins { get; init; }
    public required string Note { get; init; }
}
