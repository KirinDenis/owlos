namespace Owlos.Protocol;

/// <summary>What a transfer carries.</summary>
public enum TransferKind : byte
{
    Wiring = 1,
    Frame = 2,
    /// <summary>The settings of a screen the controller draws itself (docs/PROTOCOL.md 8.1): for the display START names.</summary>
    Screen = 3,

    /// <summary>What only the server knows for such a screen: the other controllers' values on it (docs/PROTOCOL.md 8.2).</summary>
    Values = 4,

    /// <summary>The histories on such a screen, its graphs' and its values' days (docs/PROTOCOL.md 8.3).</summary>
    Histories = 5,

    /// <summary>A firmware over the air (docs/PROTOCOL.md 12): its app, signed by the server's firmware key, into the slot the controller does not run from.</summary>
    Firmware = 6,
}
