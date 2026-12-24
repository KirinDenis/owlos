using System.Buffers.Binary;

namespace Owlos.Protocol;

/// <summary>A packet on a partner's UART (docs/PROTOCOL.md 9): COBS of the packet and its CRC-16, then a zero.</summary>
public static class UartFrame
{
    public static byte[] Encode(ReadOnlySpan<byte> packet)
    {
        byte[] checkedPacket = new byte[packet.Length + 2];
        packet.CopyTo(checkedPacket);
        BinaryPrimitives.WriteUInt16LittleEndian(checkedPacket.AsSpan(packet.Length), Crc16.Of(packet));
        byte[] cobs = Cobs.Encode(checkedPacket);
        byte[] frame = new byte[cobs.Length + 1];
        cobs.CopyTo(frame, 0);
        return frame;
    }

    /// <summary>The packet of a frame (its bytes up to the zero, without it), or null when it is broken.</summary>
    public static byte[]? Decode(ReadOnlySpan<byte> frame)
    {
        byte[]? bytes = Cobs.Decode(frame);
        if (bytes is null || bytes.Length < 2)
        {
            return null;
        }

        ReadOnlySpan<byte> packet = bytes.AsSpan(0, bytes.Length - 2);
        ushort crc = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(bytes.Length - 2));
        if (Crc16.Of(packet) != crc)
        {
            return null;
        }

        return packet.ToArray();
    }
}
