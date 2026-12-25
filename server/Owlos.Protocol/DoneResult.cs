namespace Owlos.Protocol;

/// <summary>The controller's answer to a DONE, in its ACK.</summary>
public enum DoneResult : byte
{
    Kept = 0,
    CrcMismatch = 1,
    Unusable = 2,

    /// <summary>A firmware whose signature does not hold for the key its START named (docs/PROTOCOL.md 12): not taken.</summary>
    Unsigned = 3,

    /// <summary>A firmware older than the one the controller runs (docs/PROTOCOL.md 12): not taken over the air.</summary>
    Older = 4,
}
