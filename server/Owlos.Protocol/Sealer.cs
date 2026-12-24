using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Owlos.Protocol;

/// <summary>
/// Seals and opens the packets of one key (docs/PROTOCOL.md 4): AES-128-GCM,
/// the nonce the packet's seq and 8 zero bytes, the associated data the header
/// and the clear prefix, the tag after the body. One thread at a time: each
/// session has its own.
/// </summary>
public sealed class Sealer : IDisposable
{
    private readonly AesGcm _aes;

    public Sealer(byte[] key)
    {
        _aes = new AesGcm(key, Packets.TagSize);
    }

    public byte[] Seal(PacketType type, ushort session, uint seq, PacketFlags flags, ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> body)
    {
        int length = prefix.Length + body.Length;
        if (length > Packets.MaxBody)
        {
            throw new ArgumentException($"A body of {length} bytes; a packet holds {Packets.MaxBody}.", nameof(body));
        }

        byte[] packet = new byte[Packets.HeaderSize + length + Packets.TagSize];
        PacketHeader header = new PacketHeader(type, session, seq, (ushort)length, flags & ~PacketFlags.Plain);
        header.Write(packet);
        prefix.CopyTo(packet.AsSpan(Packets.HeaderSize));
        Span<byte> nonce = stackalloc byte[12];
        Nonce(seq, nonce);
        int bodyAt = Packets.HeaderSize + prefix.Length;
        _aes.Encrypt(nonce, body, packet.AsSpan(bodyAt, body.Length), packet.AsSpan(Packets.HeaderSize + length, Packets.TagSize),
                     packet.AsSpan(0, bodyAt));
        return packet;
    }

    /// <summary>The sealed part of the body, opened; null when the tag does not match (a wrong key, a changed byte).</summary>
    public byte[]? Open(ReadOnlySpan<byte> packet, PacketHeader header)
    {
        int prefix = Packets.PrefixSize(header.Type);
        int sealedLength = header.Length - prefix;
        if (header.IsPlain || sealedLength < 0 || packet.Length != Packets.HeaderSize + header.Length + Packets.TagSize)
        {
            return null;
        }

        byte[] plain = new byte[sealedLength];
        Span<byte> nonce = stackalloc byte[12];
        Nonce(header.Seq, nonce);
        int bodyAt = Packets.HeaderSize + prefix;
        try
        {
            _aes.Decrypt(nonce, packet.Slice(bodyAt, sealedLength), packet.Slice(Packets.HeaderSize + header.Length, Packets.TagSize), plain,
                         packet.Slice(0, bodyAt));
        }
        catch (CryptographicException)
        {
            return null;
        }

        return plain;
    }

    public void Dispose() => _aes.Dispose();

    private static void Nonce(uint seq, Span<byte> nonce)
    {
        nonce.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(nonce, seq);
    }
}
