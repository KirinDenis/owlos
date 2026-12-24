namespace Owlos.Protocol;

/// <summary>HELLO's clear prefix (docs/PROTOCOL.md 5): read before the seal, to find the controller and its key.</summary>
public sealed record HelloPrefix(byte Version, Guid Controller, byte[] BoardNonce)
{
    public byte[] ToBytes()
    {
        byte[] bytes = new byte[Packets.HelloPrefixSize];
        bytes[0] = Version;
        Controller.TryWriteBytes(bytes.AsSpan(1, Packets.IdSize), true, out int _);
        BoardNonce.AsSpan(0, Packets.NonceSize).CopyTo(bytes.AsSpan(1 + Packets.IdSize));
        return bytes;
    }

    /// <summary>The prefix of a HELLO whose header TryRead has read; null when the body is shorter than a prefix.</summary>
    public static HelloPrefix? Of(ReadOnlySpan<byte> packet, PacketHeader header)
    {
        if (header.Type != PacketType.Hello || header.Length < Packets.HelloPrefixSize)
        {
            return null;
        }

        ReadOnlySpan<byte> prefix = packet.Slice(Packets.HeaderSize, Packets.HelloPrefixSize);
        return new HelloPrefix(prefix[0], new Guid(prefix.Slice(1, Packets.IdSize), true), prefix.Slice(1 + Packets.IdSize, Packets.NonceSize).ToArray());
    }
}
