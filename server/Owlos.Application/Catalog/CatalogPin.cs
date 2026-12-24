namespace Owlos.Application;

/// <summary>
/// A pin a driver needs: its role, its label, what the GPIO must be able to
/// do ("in", "out", "analog", "pwm") and the bus it belongs to ("i2c",
/// "spi"): devices on one bus share its pins of the same role.
/// </summary>
public sealed class CatalogPin
{
    public const string In = "in";
    public const string Out = "out";
    public const string AnalogIn = "analog";
    public const string PwmOut = "pwm";

    public required string Role { get; init; }
    public required string Title { get; init; }
    public IReadOnlyList<string> Can { get; init; } = Array.Empty<string>();
    public string? Bus { get; init; }
    public bool Optional { get; init; }
}
