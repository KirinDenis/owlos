namespace Owlos.Protocol;

/// <summary>The protocol's numbers (docs/PROTOCOL.md 2 and 7): sizes, the magic, the delivery's timing.</summary>
public static class Packets
{
    /// <summary>The bytes "OWLS" on the wire, read as a little-endian u32.</summary>
    public const uint Magic = 0x534C574F;

    public const byte Version = 1;

    public const int HeaderSize = 15;

    public const int TagSize = 16;

    public const int MaxPacket = 1400;

    /// <summary>The largest body: a packet of MaxPacket with its header and its tag.</summary>
    public const int MaxBody = MaxPacket - HeaderSize - TagSize;

    /// <summary>The board's and the server's random numbers of a session.</summary>
    public const int NonceSize = 16;

    public const int IdSize = 16;

    /// <summary>A controller's secret: 32 random bytes.</summary>
    public const int SecretSize = 32;

    /// <summary>An AES-128 key of a session.</summary>
    public const int KeySize = 16;

    public const int HelloPrefixSize = 1 + IdSize + NonceSize;

    public const int WelcomePrefixSize = NonceSize;

    /// <summary>What a FORWARD adds around a child's packet: its own header and tag, the link and the address.</summary>
    public const int ForwardOverhead = HeaderSize + TagSize + 1 + 6;

    /// <summary>What a DATA's body has before its bytes: the transfer and the chunk's index.</summary>
    public const int DataOverhead = 1 + 2;

    /// <summary>The values one controller may declare.</summary>
    public const int MaxValues = 128;

    /// <summary>DATA chunks in flight at once (Go-Back-N, as in ViewOwl).</summary>
    public const int Window = 8;

    /// <summary>Sends of one DATA chunk before its transfer fails: the first and three again.</summary>
    public const int ChunkSends = 4;

    /// <summary>How long a DATA chunk waits for its ACK.</summary>
    public static readonly TimeSpan ChunkWait = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The waits of a message that needs an ACK, after each of its four sends:
    /// sent again after 500 ms, 1 s, 2 s, and lost 4 s after the fourth.
    /// </summary>
    public static readonly TimeSpan[] MessageWaits =
    {
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
    };

    /// <summary>The clear prefix of a type: HELLO's id and nonce, WELCOME's nonce; none for the others.</summary>
    public static int PrefixSize(PacketType type)
    {
        if (type == PacketType.Hello)
        {
            return HelloPrefixSize;
        }

        if (type == PacketType.Welcome)
        {
            return WelcomePrefixSize;
        }

        return 0;
    }

    /// <summary>The bytes one DATA carries in a packet of at most this size.</summary>
    public static int ChunkFor(int maxPacket) => maxPacket - HeaderSize - TagSize - DataOverhead;
}
