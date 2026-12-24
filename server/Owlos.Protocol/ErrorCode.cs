namespace Owlos.Protocol;

/// <summary>Why the server refuses (docs/PROTOCOL.md 5, ERROR).</summary>
public enum ErrorCode : byte
{
    UnknownController = 1,
    WrongKey = 2,
    Refused = 3,
    OldHello = 4,
    Busy = 5,
    Version = 6,
    TransferFailed = 7,
    NoSession = 8,
}
