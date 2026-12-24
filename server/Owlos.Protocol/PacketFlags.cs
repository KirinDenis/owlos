namespace Owlos.Protocol;

/// <summary>The header's flags (docs/PROTOCOL.md 3).</summary>
[Flags]
public enum PacketFlags : ushort
{
    None = 0,

    /// <summary>The last DATA of a transfer.</summary>
    Last = 0x0001,

    /// <summary>A message sent again: a new packet, the same message.</summary>
    Retry = 0x0002,

    /// <summary>The sender ends the session after this packet.</summary>
    Bye = 0x0010,

    /// <summary>On CONFIG: restart once the ACK is sent.</summary>
    Restart = 0x0020,

    /// <summary>Not sealed, no tag: an ERROR outside a session, or a partner's packet on a UART.</summary>
    Plain = 0x0040,
}
