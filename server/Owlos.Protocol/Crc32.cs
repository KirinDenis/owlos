namespace Owlos.Protocol;

/// <summary>
/// The standard CRC32 (zlib's; esp_rom_crc32_le(0, ...) on the ESP32):
/// polynomial 0xEDB88320 reflected, start 0xFFFFFFFF, final xor 0xFFFFFFFF.
/// "123456789" gives 0xCBF43926.
/// </summary>
public static class Crc32
{
    private static readonly uint[] Table = MakeTable();

    public static uint Of(ReadOnlySpan<byte> bytes) => Add(Start, bytes) ^ 0xFFFFFFFFu;

    /// <summary>For bytes that come in pieces: Add from Start, then End.</summary>
    public const uint Start = 0xFFFFFFFFu;

    public static uint Add(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
        {
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    public static uint End(uint crc) => crc ^ 0xFFFFFFFFu;

    private static uint[] MakeTable()
    {
        uint[] table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int bit = 0; bit < 8; bit++)
            {
                if ((c & 1) != 0)
                {
                    c = 0xEDB88320u ^ (c >> 1);
                }
                else
                {
                    c >>= 1;
                }
            }

            table[i] = c;
        }

        return table;
    }
}
