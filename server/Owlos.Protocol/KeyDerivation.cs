using System.Security.Cryptography;
using System.Text;

namespace Owlos.Protocol;

/// <summary>The keys of a session from the controller's secret (docs/PROTOCOL.md 4): HKDF-SHA256.</summary>
public static class KeyDerivation
{
    private static readonly byte[] HelloInfo = Encoding.ASCII.GetBytes("owlos v1 hello");
    private static readonly byte[] LinkInfo = Encoding.ASCII.GetBytes("owlos v1 link");

    /// <summary>The key of one HELLO: new with every board nonce.</summary>
    public static byte[] Hello(ReadOnlySpan<byte> secret, ReadOnlySpan<byte> boardNonce)
    {
        byte[] key = new byte[Packets.KeySize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, key, boardNonce, HelloInfo);
        return key;
    }

    /// <summary>The two keys of a session: one for each direction, from both sides' nonces.</summary>
    public static LinkKeys Link(ReadOnlySpan<byte> secret, ReadOnlySpan<byte> boardNonce, ReadOnlySpan<byte> serverNonce)
    {
        byte[] salt = new byte[Packets.NonceSize * 2];
        boardNonce.CopyTo(salt);
        serverNonce.CopyTo(salt.AsSpan(Packets.NonceSize));
        byte[] both = new byte[Packets.KeySize * 2];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, both, salt, LinkInfo);
        return new LinkKeys(both.AsSpan(0, Packets.KeySize).ToArray(), both.AsSpan(Packets.KeySize).ToArray());
    }
}
