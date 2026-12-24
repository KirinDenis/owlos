namespace Owlos.Domain;

/// <summary>
/// One device of a controller's wiring (docs/ARCHITECTURE.md 3): a driver of
/// catalog/drivers.json on certain pins, with its options. Its id names its
/// values ("dht1" has dht1.temperature); its title is the person's own word
/// for it ("Kitchen window").
/// </summary>
public sealed record WiringDevice(string Id, string Driver, string Title, int Place, IReadOnlyList<WiringPin> Pins, IReadOnlyList<WiringOption> Options)
{
    /// <summary>On the controller's own pins.</summary>
    public const int OwnPins = 0;

    /// <summary>On the pins of its partner board (an Arduino on a UART).</summary>
    public const int PartnerPins = 1;

    /// <summary>The built-in device every controller has: its own health, from its PING (rssi, heap, uptime, temp).</summary>
    public const string SystemId = "sys";

    public const int MaxDevices = 32;
}
