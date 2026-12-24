namespace Owlos.Protocol;

/// <summary>The controller's answer to a DONE, in its ACK.</summary>
public enum DoneResult : byte
{
    Kept = 0,
    CrcMismatch = 1,
    Unusable = 2,
}
