using System.Buffers.Text;
using System.Globalization;

namespace Owlos.Protocol;

/// <summary>
/// What a controller needs to find and open the server, in one line
/// (docs/PROTOCOL.md 10): "owl1 host port id secret" - the id 32 hex digits,
/// the secret 43 characters of base64url (32 bytes).
/// </summary>
public sealed record SetupLine(string Host, int Port, Guid Id, string Secret)
{
    public const string Tag = "owl1";

    public string Format() => $"{Tag} {Host} {Port.ToString(CultureInfo.InvariantCulture)} {Id:N} {Secret}";

    public static SetupLine? Parse(string? line)
    {
        if (line is null)
        {
            return null;
        }

        string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5 || parts[0] != Tag || parts[1].Length is 0 or > 253)
        {
            return null;
        }

        if (!int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
        {
            return null;
        }

        if (!Guid.TryParseExact(parts[3], "N", out Guid id) || SecretBytes(parts[4]) is null)
        {
            return null;
        }

        return new SetupLine(parts[1], port, id, parts[4]);
    }

    /// <summary>The 32 bytes of a secret written as base64url; null when it is not that.</summary>
    public static byte[]? SecretBytes(string? secret)
    {
        if (secret is null || secret.Length != 43)
        {
            return null;
        }

        try
        {
            byte[] bytes = Base64Url.DecodeFromChars(secret);
            return bytes.Length == Packets.SecretSize ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
