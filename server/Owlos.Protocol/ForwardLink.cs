namespace Owlos.Protocol;

/// <summary>How a child reaches its gateway.</summary>
public enum ForwardLink : byte
{
    EspNow = 1,
    Uart = 2,
}
