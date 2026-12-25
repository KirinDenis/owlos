namespace Owlos.Domain;

/// <summary>
/// The words of a device's "state" value (docs/PROTOCOL.md 5): how the
/// controller's driver of that device is doing. Every device of a wiring has one.
/// </summary>
public static class DeviceState
{
    public const string Ok = "ok";
    public const string Starting = "starting";
    /// <summary>It reads, and its numbers still settle: a CCS811's first 20 minutes.</summary>
    public const string WarmingUp = "warming_up";
    public const string NoAnswer = "no_answer";
    public const string BadPins = "bad_pins";
    public const string UnknownDriver = "unknown_driver";
    /// <summary>A display whose width or height is not one its panel has: it is left dark.</summary>
    public const string BadSize = "bad_size";

    /// <summary>What is wrong, for a person; null when nothing is (ok, starting, warming_up, or a word this server does not know yet).</summary>
    public static string? Problem(string state) => state switch
    {
        NoAnswer => "it does not answer: check its wires and its power",
        BadPins => "its pins do not suit it",
        UnknownDriver => "this firmware has no such driver: update the firmware",
        BadSize => "its width or height is not one its panel has",
        _ => null,
    };
}
