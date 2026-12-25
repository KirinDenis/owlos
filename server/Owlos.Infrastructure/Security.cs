using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Owlos.Application;

namespace Owlos.Infrastructure;

/// <summary>
/// PBKDF2-SHA256 (README.md 2): 600 000 iterations unless
/// Accounts:Iterations says otherwise, a 16-byte salt, a 32-byte hash, stored with its
/// parameters - "pbkdf2-sha256$600000$&lt;salt&gt;$&lt;hash&gt;" - so they can
/// be raised later: a hash made with fewer iterations is rehashed at the next
/// sign-in. The idea is OWLOS-LAN's Accounts.cs Hash() (commit a22dc49d).
/// Half the machine's cores hash at once, one at least: a crowd of sign-ins
/// waits its turn, and the controllers' sessions keep a core of their own.
/// </summary>
public sealed class Pbkdf2Hasher : IPasswordHasher
{
    private readonly int _iterations;

    /// <summary>Accounts:Iterations for new hashes.</summary>
    public Pbkdf2Hasher(IOptions<AccountsOptions> options)
    {
        _iterations = options.Value.Iterations;
    }

    public const int DefaultIterations = 600_000;
    private const string Scheme = "pbkdf2-sha256";

    /// <summary>How many hash at once, of all the hashers: half the cores, one at least.</summary>
    public static readonly int AtOnce = Math.Max(1, Environment.ProcessorCount / 2);
    private static readonly SemaphoreSlim Turn = new SemaphoreSlim(AtOnce, AtOnce);

    public async Task<string> Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = await Derive(password, salt, _iterations);
        return $"{Scheme}${_iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public async Task<(bool Ok, bool NeedsRehash)> Verify(string password, string stored)
    {
        string[] parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], out int n) || n < 1)
        {
            return (false, false);
        }

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return (false, false);
        }

        bool ok = CryptographicOperations.FixedTimeEquals(await Derive(password, salt, n), expected);
        return (ok, ok && n < _iterations);
    }

    /// <summary>The slow part, in its turn: waiting costs no thread, only the hashing does.</summary>
    private static async Task<byte[]> Derive(string password, byte[] salt, int n)
    {
        await Turn.WaitAsync();
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, n, HashAlgorithmName.SHA256, 32);
        }
        finally
        {
            Turn.Release();
        }
    }
}

/// <summary>
/// TOTP, RFC 6238 over HOTP (RFC 4226): HMAC-SHA1, 30-second steps, 6 digits -
/// what every authenticator app reads from an otpauth:// URI. A code of the
/// step before or after is taken too (a clock a little off).
/// </summary>
public sealed class Totp : ITotp
{
    public const int Step = 30;

    public byte[] NewSecret() => RandomNumberGenerator.GetBytes(20);

    /// <summary>HOTP: the code of one counter value (RFC 4226 5.3).</summary>
    public static string Code(byte[] secret, long counter, int digits = 6)
    {
        Span<byte> msg = stackalloc byte[8];
        for (int i = 7; i >= 0; i--)
        {
            msg[i] = (byte)counter;
            counter >>= 8;
        }

        byte[] mac = HMACSHA1.HashData(secret, msg);
        int o = mac[^1] & 0x0F;                                   // dynamic truncation: the offset is the last nibble
        int bin = ((mac[o] & 0x7F) << 24) | (mac[o + 1] << 16) | (mac[o + 2] << 8) | mac[o + 3];
        int mod = (int)Math.Pow(10, digits);
        return (bin % mod).ToString().PadLeft(digits, '0');
    }

    public static long StepOf(DateTimeOffset t) => t.ToUnixTimeSeconds() / Step;

    public long? Match(byte[] secret, string code, DateTimeOffset now)
    {
        if (code.Length != 6 || !code.All(char.IsAsciiDigit))
        {
            return null;
        }

        long step = StepOf(now);
        for (int d = -1; d <= 1; d++)
        {
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, step + d)), Encoding.ASCII.GetBytes(code)))
            {
                return step + d;
            }
        }

        return null;
    }

    public string Base32(byte[] data)
    {
        const string abc = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        StringBuilder sb = new StringBuilder();
        int buffer = 0;
        int bits = 0;
        foreach (byte b in data)
        {
            buffer = (buffer << 8) | b; bits += 8;
            while (bits >= 5)
            {
                sb.Append(abc[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0)
        {
            sb.Append(abc[(buffer << (5 - bits)) & 31]);
        }

        return sb.ToString();
    }

    public static byte[] FromBase32(string text)
    {
        const string abc = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        List<byte> bytes = new List<byte>();
        int buffer = 0;
        int bits = 0;
        foreach (char ch in text.ToUpperInvariant().Where(c => c != '=' && c != ' '))
        {
            int v = abc.IndexOf(ch);
            if (v < 0)
            {
                throw new FormatException("not base32");
            }

            buffer = (buffer << 5) | v; bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)(buffer >> (bits - 8)));
                bits -= 8;
            }
        }

        return bytes.ToArray();
    }

    public string Uri(string issuer, string account, byte[] secret) =>
        $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(account)}" +
        $"?secret={Base32(secret)}&issuer={System.Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits=6&period={Step}";
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed class SystemRandom : IRandom
{
    public byte[] Bytes(int count) => RandomNumberGenerator.GetBytes(count);
}

/// <summary>
/// The admins' TOTP secrets sealed at rest (README.md 4): AES-256-GCM with a
/// key derived from the pepper, bound to the admin's id, so a copied database
/// (a backup, a dump) holds no secret that makes a code. Wraps any store.
/// Stored as 0x01 | nonce (12) | tag (16) | ciphertext. A secret written
/// before sealing (the bare 20 bytes) is still read, and sealed in place on
/// that first read.
/// </summary>
public sealed class SealedAdminSecrets : IAdminSecrets
{
    private readonly IAdminSecrets _inner;
    private readonly byte[] _key;

    /// <summary>inner: the table (EfAdminSecrets); the key is derived from the pepper.</summary>
    public SealedAdminSecrets(IAdminSecrets inner, EmailKeys keys)
    {
        _inner = inner;
        _key = keys.Derive("totp seal v1");
    }

    private const byte Version = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    // A bare secret is 20 bytes (Totp.NewSecret); a sealed one is 49.
    public static bool IsSealed(byte[] stored) => stored.Length > 1 + NonceSize + TagSize + 16 && stored[0] == Version;

    public byte[] Seal(Guid userId, byte[] secret)
    {
        byte[] box = new byte[1 + NonceSize + TagSize + secret.Length];
        box[0] = Version;
        Span<byte> nonce = box.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using AesGcm aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, secret, box.AsSpan(1 + NonceSize + TagSize), box.AsSpan(1 + NonceSize, TagSize), userId.ToByteArray());
        return box;
    }

    public byte[] Open(Guid userId, byte[] box)
    {
        byte[] secret = new byte[box.Length - 1 - NonceSize - TagSize];
        using AesGcm aes = new AesGcm(_key, TagSize);
        aes.Decrypt(box.AsSpan(1, NonceSize), box.AsSpan(1 + NonceSize + TagSize), box.AsSpan(1 + NonceSize, TagSize), secret, userId.ToByteArray());
        return secret;
    }

    public async Task<(byte[] Secret, long LastStep)?> Get(Guid userId)
    {
        if (await _inner.Get(userId) is not { } s)
        {
            return null;
        }

        if (IsSealed(s.Secret))
        {
            return (Open(userId, s.Secret), s.LastStep);
        }

        // A bare secret from before sealing: sealed in place now, keeping its last step.
        await _inner.Set(userId, Seal(userId, s.Secret), DateTimeOffset.UtcNow);
        if (s.LastStep > 0)
        {
            await _inner.Use(userId, s.LastStep);
        }

        return s;
    }

    public Task Set(Guid userId, byte[] secret, DateTimeOffset now) => _inner.Set(userId, Seal(userId, secret), now);

    public Task<bool> Use(Guid userId, long step) => _inner.Use(userId, step);

    public Task Remove(Guid userId) => _inner.Remove(userId);
}
