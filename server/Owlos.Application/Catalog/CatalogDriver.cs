namespace Owlos.Application;

/// <summary>
/// A driver of catalog/drivers.json: what kind of device it runs, its pins
/// and what each must be able to do, its options, and the values it declares
/// (besides the "state" every device has).
/// </summary>
public sealed class CatalogDriver
{
    public const string Sensor = "sensor";
    public const string Actuator = "actuator";
    public const string Display = "display";
    public const string Link = "link";

    /// <summary>The driver of a partner board on a UART: at most one in a wiring, the devices on the partner's pins need it.</summary>
    public const string PartnerId = "partner";

    public required string Id { get; init; }
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public IReadOnlyList<CatalogPin> Pins { get; init; } = Array.Empty<CatalogPin>();
    public IReadOnlyList<CatalogOption> Options { get; init; } = Array.Empty<CatalogOption>();
    public IReadOnlyList<CatalogValue> Values { get; init; } = Array.Empty<CatalogValue>();
    /// <summary>A display of a fixed size (a round 240x240); null: its width and height are options.</summary>
    public CatalogSize? Size { get; init; }

    public CatalogPin? Pin(string role) => Pins.FirstOrDefault(p => p.Role == role);

    public CatalogOption? Option(string key) => Options.FirstOrDefault(o => o.Key == key);
}
