namespace Owlos.Protocol;

/// <summary>A packet with no seal (PLAIN): an ERROR outside a session, a partner's packet on a UART.</summary>
public static class PlainPacket
{
    public static byte[] Make(PacketType type, ushort session, uint seq, PacketFlags flags, ReadOnlySpan<byte> body)
    {
        if (body.Length > Packets.MaxBody)
        {
            throw new ArgumentException($"A body of {body.Length} bytes; a packet holds {Packets.MaxBody}.", nameof(body));
        }

        byte[] packet = new byte[Packets.HeaderSize + body.Length];
        new PacketHeader(type, session, seq, (ushort)body.Length, flags | PacketFlags.Plain).Write(packet);
        body.CopyTo(packet.AsSpan(Packets.HeaderSize));
        return packet;
    }

    /// <summary>The body of a PLAIN packet whose header TryRead has read.</summary>
    public static byte[] Body(ReadOnlySpan<byte> packet, PacketHeader header) => packet.Slice(Packets.HeaderSize, header.Length).ToArray();
}
