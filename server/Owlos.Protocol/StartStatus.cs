namespace Owlos.Protocol;

/// <summary>The controller's answer to a START, in its ACK.</summary>
public enum StartStatus : byte
{
    Send = 0,
    Have = 1,
    TooBig = 2,
    Busy = 3,
}
