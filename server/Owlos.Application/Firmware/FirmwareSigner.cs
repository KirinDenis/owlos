using System.Buffers.Text;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>
/// The server's firmware key (README.md 6, docs/PROTOCOL.md 12): a controller takes a firmware over the air only when
/// this key signed it. ECDSA P-256, made from the pepper - HKDF, "owlos firmware key v1", 48 bytes, into the curve's
/// numbers as FIPS 186-4 B.4.1 says - so there is still one thing to back up, and the same pepper always gives the same
/// key: a controller given its signer once takes this server's firmware for good, across restarts and restores. The key
/// is held in memory only, signs a firmware as it goes out, and no build ever sees it.
/// </summary>
public sealed class FirmwareSigner : IDisposable
{
    /// <summary>The bytes the key is made from.</summary>
    public const int SeedBytes = 48;

    /// <summary>The order of P-256's base point.</summary>
    private static readonly BigInteger Order =
        BigInteger.Parse("0FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551", NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private readonly ECDsa _key;

    public FirmwareSigner(EmailKeys keys)
        : this(keys.Derive("firmware key v1", SeedBytes))
    {
    }

    /// <summary>The key made from these 48 bytes - the pepper's, or a test's own - which are zeroed once it is.</summary>
    public FirmwareSigner(byte[] seed)
    {
        if (seed.Length != SeedBytes)
        {
            throw new ArgumentException($"The firmware key is made from {SeedBytes} bytes.", nameof(seed));
        }

        // d in 1..n-1, from a number 64 bits longer than n, so that every d is as likely as another
        BigInteger c = new BigInteger(seed, isUnsigned: true, isBigEndian: true);
        BigInteger d = (c % (Order - 1)) + 1;
        byte[] raw = d.ToByteArray(isUnsigned: true, isBigEndian: true);
        byte[] secret = new byte[32];
        raw.CopyTo(secret, secret.Length - raw.Length);
        _key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = secret });
        CryptographicOperations.ZeroMemory(secret);
        CryptographicOperations.ZeroMemory(raw);
        CryptographicOperations.ZeroMemory(seed);

        ECParameters p = _key.ExportParameters(false);
        byte[] q = new byte[StartMessage.KeyBytes];
        q[0] = 4;
        p.Q.X!.CopyTo(q, 1);
        p.Q.Y!.CopyTo(q, 33);
        PublicKey = q;
        Fingerprint = FingerprintOf(q);
    }

    /// <summary>Its public key as a firmware's START carries it: 0x04, then X and Y.</summary>
    public byte[] PublicKey { get; }

    /// <summary>Its signer, what a controller is given over USB to take its firmware: 22 characters of base64url.</summary>
    public string Fingerprint { get; }

    /// <summary>
    /// A firmware's signature for one controller: ECDSA over FirmwareSignature.Digest - the controller's id and the
    /// SHA-256 of all the firmware's bytes - r and s of 32 bytes each. It holds on that controller alone.
    /// </summary>
    public byte[] Sign(byte[] firmware, Guid controller) =>
        _key.SignHash(FirmwareSignature.Digest(controller, firmware), DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    /// <summary>The signer of a public key: the first 16 bytes of its SHA-256, as 22 characters of base64url.</summary>
    public static string FingerprintOf(byte[] publicKey) => Base64Url.EncodeToString(SHA256.HashData(publicKey).AsSpan(0, Hello.SignerBytes));

    public void Dispose() => _key.Dispose();
}
