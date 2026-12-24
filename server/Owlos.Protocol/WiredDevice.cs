namespace Owlos.Protocol;

/// <summary>One device of a wiring as the controller gets it: its id, its driver, where its pins are (0 own, 1 the partner's), pins, options.</summary>
public sealed record WiredDevice(string Id, string Driver, byte Place, IReadOnlyList<WiredPin> Pins, IReadOnlyList<WiredOption> Options)
{
    public const byte OwnPins = 0;
    public const byte PartnerPins = 1;
}
