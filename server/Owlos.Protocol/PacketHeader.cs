using System.Buffers.Binary;

namespace Owlos.Protocol;

/// <summary>The 15 bytes every packet starts with (docs/PROTOCOL.md 2): ViewOwl's header, OWLOS's magic.</summary>
public readonly record struct PacketHeader(PacketType Type, ushort Session, uint Seq, ushort Length, PacketFlags Flags)
{
    public bool IsPlain => (Flags & PacketFlags.Plain) != 0;

    public void Write(Span<byte> to)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(to, Packets.Magic);
        to[4] = (byte)Type;
        BinaryPrimitives.WriteUInt16LittleEndian(to.Slice(5), Session);
        BinaryPrimitives.WriteUInt32LittleEndian(to.Slice(7), Seq);
        BinaryPrimitives.WriteUInt16LittleEndian(to.Slice(11), Length);
        BinaryPrimitives.WriteUInt16LittleEndian(to.Slice(13), (ushort)Flags);
    }

    /// <summary>
    /// The header of a datagram that is one of ours, whole: the magic, a body
    /// no longer than MaxBody, and a length that fits the datagram exactly
    /// (with the tag, unless PLAIN). False for anything else - it is dropped.
    /// </summary>
    public static bool TryRead(ReadOnlySpan<byte> datagram, out PacketHeader header)
    {
        header = default;
        if (datagram.Length < Packets.HeaderSize || datagram.Length > Packets.MaxPacket)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(datagram) != Packets.Magic)
        {
            return false;
        }

        PacketType type = (PacketType)datagram[4];
        ushort session = BinaryPrimitives.ReadUInt16LittleEndian(datagram.Slice(5));
        uint seq = BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(7));
        ushort length = BinaryPrimitives.ReadUInt16LittleEndian(datagram.Slice(11));
        PacketFlags flags = (PacketFlags)BinaryPrimitives.ReadUInt16LittleEndian(datagram.Slice(13));
        if (length > Packets.MaxBody)
        {
            return false;
        }

        int tag = (flags & PacketFlags.Plain) != 0 ? 0 : Packets.TagSize;
        if (datagram.Length != Packets.HeaderSize + length + tag)
        {
            return false;
        }

        header = new PacketHeader(type, session, seq, length, flags);
        return true;
    }
}
