using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// The e-mail key (README.md 2): HMAC-SHA256(pepper, lower(trim(email))).
/// The database holds only this; the pepper lives outside it (Accounts:Pepper,
/// a secret of the settings), so a leaked database shows no address and
/// cannot be searched with a list of known ones. The same address always
/// gives the same key - that is how sign-in, recovery and the admin's
/// search find an account from what a person types.
/// </summary>
public sealed class EmailKeys
{
    /// <summary>A pepper shorter than this is refused (32 random bytes are made when none is set).</summary>
    public const int MinPepperBytes = 32;

    private readonly byte[] _pepper;

    /// <summary>Accounts:Pepper, which the settings check has found is base64 of 32+ bytes.</summary>
    public EmailKeys(IOptions<AccountsOptions> options)
    {
        byte[]? pepper = ParsePepper(options.Value.Pepper);
        if (pepper is null || pepper.Length < MinPepperBytes)
        {
            throw new ArgumentException($"Accounts:Pepper needs {MinPepperBytes} bytes at least.", nameof(options));
        }

        _pepper = pepper;
    }

    /// <summary>The key of an address already normalised (EmailAddress.TryNormalize).</summary>
    public byte[] Of(string normalizedEmail) => HMACSHA256.HashData(_pepper, Encoding.UTF8.GetBytes(normalizedEmail));

    /// <summary>
    /// A key of its own for another secret job (sealing the admins' TOTP
    /// secrets): HKDF from the same pepper, so there is still one thing to
    /// back up, and no key of one job opens another.
    /// </summary>
    public byte[] Derive(string purpose) => Derive(purpose, 32);

    /// <summary>As Derive, this many bytes: the firmware key is made from 48 (FirmwareSigner).</summary>
    public byte[] Derive(string purpose, int length) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, _pepper, length, info: Encoding.UTF8.GetBytes("owlos " + purpose));

    /// <summary>The key of whatever a person typed, when it has the shape of an address.</summary>
    public bool TryOf(string? raw, out byte[] key)
    {
        key = [];
        if (!EmailAddress.TryNormalize(raw, out string? email))
        {
            return false;
        }

        key = Of(email);
        return true;
    }

    /// <summary>32 fresh random bytes as base64: a new pepper (tools/secrets.ps1 makes its own the same way).</summary>
    public static string NewPepper() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(MinPepperBytes));

    /// <summary>A pepper from the settings: base64 of 32+ bytes; null when it is not that.</summary>
    public static byte[]? ParsePepper(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            byte[] b = Convert.FromBase64String(text.Trim());
            return b.Length >= MinPepperBytes ? b : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

