namespace Owlos.Protocol;

/// <summary>
/// Consistent Overhead Byte Stuffing: bytes with no zero in them, so a zero
/// can end each packet on a UART (docs/PROTOCOL.md 9).
/// </summary>
public static class Cobs
{
    public static byte[] Encode(ReadOnlySpan<byte> data)
    {
        byte[] output = new byte[data.Length + (data.Length / 254) + 2];
        int codeAt = 0;
        int write = 1;
        byte code = 1;
        foreach (byte b in data)
        {
            if (b == 0)
            {
                output[codeAt] = code;
                codeAt = write;
                write++;
                code = 1;
                continue;
            }

            output[write] = b;
            write++;
            code++;
            if (code == 0xFF)
            {
                output[codeAt] = code;
                codeAt = write;
                write++;
                code = 1;
            }
        }

        output[codeAt] = code;
        return output.AsSpan(0, write).ToArray();
    }

    /// <summary>The bytes back, or null when these are not COBS (a zero inside, a block that runs past the end).</summary>
    public static byte[]? Decode(ReadOnlySpan<byte> encoded)
    {
        byte[] output = new byte[encoded.Length];
        int read = 0;
        int write = 0;
        while (read < encoded.Length)
        {
            byte code = encoded[read];
            read++;
            if (code == 0)
            {
                return null;
            }

            for (int i = 1; i < code; i++)
            {
                if (read >= encoded.Length || encoded[read] == 0)
                {
                    return null;
                }

                output[write] = encoded[read];
                write++;
                read++;
            }

            if (code != 0xFF && read < encoded.Length)
            {
                output[write] = 0;
                write++;
            }
        }

        return output.AsSpan(0, write).ToArray();
    }
}
