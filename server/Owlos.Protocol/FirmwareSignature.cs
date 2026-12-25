using System.Security.Cryptography;
using System.Text;

namespace Owlos.Protocol;

/// <summary>
/// What a firmware over the air is signed as (docs/PROTOCOL.md 12), the same on the server, on the boards and in the
/// tests' board: the signature is over Digest - "OWLOS firmware", the controller's id as HELLO carries it, and the
/// SHA-256 of all the firmware's bytes - so a firmware signed for one controller holds on no other. And a controller
/// takes no firmware older than the one it runs (Older): an older OWLOS goes to it over USB, never over the air.
/// </summary>
public static class FirmwareSignature
{
    /// <summary>The words the signed bytes begin with: a signature made for anything else never passes for a firmware's.</summary>
    public static readonly byte[] Words = Encoding.ASCII.GetBytes("OWLOS firmware");

    /// <summary>The SHA-256 the signature is over, for this controller and these bytes.</summary>
    public static byte[] Digest(Guid controller, byte[] firmware)
    {
        byte[] signed = new byte[Words.Length + Packets.IdSize + 32];
        Words.CopyTo(signed, 0);
        controller.TryWriteBytes(signed.AsSpan(Words.Length, Packets.IdSize), true, out int _);
        SHA256.HashData(firmware).CopyTo(signed, Words.Length + Packets.IdSize);
        return SHA256.HashData(signed);
    }

    /// <summary>
    /// Whether firmware a is an older OWLOS than b: the numbers of each up to a "+" or a "-" ("0.1.0+3fa2c1d09e8b" is
    /// 0, 1, 0), one by one. Two builds of the same OWLOS are neither; a version that starts with no number is never older.
    /// </summary>
    public static bool Older(string a, string b)
    {
        if (!Numbers(a, out int[] x) || !Numbers(b, out int[] y))
        {
            return false;
        }

        for (int i = 0; i < x.Length; i++)
        {
            if (x[i] != y[i])
            {
                return x[i] < y[i];
            }
        }

        return false;
    }

    /// <summary>The first three numbers of a version, a missing one 0; false when it starts with no number.</summary>
    private static bool Numbers(string version, out int[] numbers)
    {
        numbers = new int[3];
        if (version.Length == 0 || !char.IsAsciiDigit(version[0]))
        {
            return false;
        }

        int at = 0;
        for (int i = 0; i < numbers.Length && at < version.Length && char.IsAsciiDigit(version[at]); i++)
        {
            int n = 0;
            while (at < version.Length && char.IsAsciiDigit(version[at]))
            {
                n = n < 100_000_000 ? n * 10 + (version[at] - '0') : n;
                at++;
            }

            numbers[i] = n;
            if (at >= version.Length || version[at] != '.')
            {
                break;
            }

            at++;
        }

        return true;
    }
}
