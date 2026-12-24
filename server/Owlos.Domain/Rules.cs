using System.Text.RegularExpressions;

namespace Owlos.Domain;

/// <summary>
/// The shape of an e-mail address. Trimmed and in small letters before it is
/// hashed (the email key, README.md 2), so one address is one account. The
/// address itself is never kept.
/// </summary>
public static partial class EmailAddress
{
    public static bool TryNormalize(string? raw, out string email)
    {
        email = (raw ?? "").Trim().ToLowerInvariant();
        if (email.Length is < 3 or > 254)
        {
            return false;
        }

        int at = email.LastIndexOf('@');
        if (at < 1 || at > 64 || at == email.Length - 1)
        {
            return false;
        }

        return Shape().IsMatch(email);
    }

    /// <summary>The part before the @ (the password rule refuses it as a password).</summary>
    public static string LocalPart(string email) => email[..Math.Max(0, email.IndexOf('@'))];

    [GeneratedRegex(@"^[^@\s\p{C}]+@[^@\s\p{C}]+\.[^@\s\p{C}.]{2,}$")]
    private static partial Regex Shape();
}

/// <summary>
/// The password rule (README.md 2): at least 10 characters, not the e-mail,
/// not one of the commonest. Long is fine; 200 is the ceiling only so a
/// request cannot be made of one enormous password.
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 10;
    public const int MaxLength = 200;

    // The commonest passwords of 10 characters or more, from the published
    // breach lists' tops; a short list on purpose (README.md 2).
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "1234567890", "0123456789", "12345678910", "123456789a", "1234567890a", "qwertyuiop", "qwertyuiop1",
        "1q2w3e4r5t", "1qaz2wsx3edc", "qwerty1234", "qwerty12345", "qwerty123456", "password12", "password123",
        "password1234", "passw0rd123", "iloveyou12", "iloveyou123", "abcdefghij", "abc1234567", "a123456789",
        "1111111111", "0000000000", "9876543210", "987654321a", "asdfghjkl1", "asdfghjkl;", "zxcvbnm123",
        "letmein123", "welcome123", "welcome1234", "football123", "baseball123", "princess123", "sunshine123",
        "superman123", "starwars123", "dragon1234", "monkey1234", "master1234", "trustno1234", "adminadmin",
        "admin12345", "administrator", "changeme123", "qazwsxedcrfv", "1qazxsw23edc", "aaaaaaaaaa", "owlos1",
        "owlos123", "computer123", "michael123", "charlie123", "jessica123", "liverpool1", "chocolate1",
    };

    /// <summary>Null when the password may be used; otherwise what is wrong with it, in words.</summary>
    public static string? Check(string? password, string email)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
        {
            return $"A password needs {MinLength} characters at least.";
        }

        if (password.Length > MaxLength)
        {
            return $"A password of {MaxLength} characters is enough.";
        }

        if (string.Equals(password, email, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(password, EmailAddress.LocalPart(email), StringComparison.OrdinalIgnoreCase))
        {
            return "A password must not be your e-mail address.";
        }

        if (Common.Contains(password) || password.Distinct().Count() <= 2)
        {
            return "That password is one of the commonest. Choose another.";
        }

        return null;
    }
}

/// <summary>A display name: what others see. Up to 40 characters, no control characters.</summary>
public static class DisplayName
{
    public const int MaxLength = 40;

    public static bool TryNormalize(string? raw, string fallback, out string name)
    {
        name = (raw ?? "").Trim();
        if (name.Length == 0)
        {
            name = fallback.Length > MaxLength ? fallback[..MaxLength] : fallback;
        }

        return name.Length <= MaxLength && !name.Any(char.IsControl);
    }
}
