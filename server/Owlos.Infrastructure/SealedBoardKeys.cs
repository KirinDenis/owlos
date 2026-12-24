using System.Security.Cryptography;
using Owlos.Application;

namespace Owlos.Infrastructure;

/// <summary>
/// The controllers' secrets in the database (docs/ARCHITECTURE.md 9): sealed
/// with AES-256-GCM under a key derived from the pepper, the controller's id
/// bound in as associated data - a box copied to another controller's row
/// does not open. Stored as version 1 | nonce (12) | tag (16) | secret.
/// </summary>
public sealed class SealedBoardKeys : IBoardKeys
{
    private const byte Version = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _key;

    public SealedBoardKeys(EmailKeys keys)
    {
        _key = keys.Derive("board key seal v1");
    }

    public byte[] Seal(Guid thingId, byte[] secret)
    {
        byte[] box = new byte[1 + NonceSize + TagSize + secret.Length];
        box[0] = Version;
        Span<byte> nonce = box.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using AesGcm aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, secret, box.AsSpan(1 + NonceSize + TagSize), box.AsSpan(1 + NonceSize, TagSize), thingId.ToByteArray());
        return box;
    }

    public byte[]? Open(Guid thingId, byte[] box)
    {
        if (box.Length <= 1 + NonceSize + TagSize || box[0] != Version)
        {
            return null;
        }

        byte[] secret = new byte[box.Length - 1 - NonceSize - TagSize];
        try
        {
            using AesGcm aes = new AesGcm(_key, TagSize);
            aes.Decrypt(box.AsSpan(1, NonceSize), box.AsSpan(1 + NonceSize + TagSize), box.AsSpan(1 + NonceSize, TagSize), secret, thingId.ToByteArray());
            return secret;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }
}
