namespace Owlos.Protocol;

/// <summary>CRC-16/CCITT-FALSE, the check of a packet on a partner's UART: polynomial 0x1021, start 0xFFFF. "123456789" gives 0x29B1.</summary>
public static class Crc16
{
    public static ushort Of(ReadOnlySpan<byte> bytes)
    {
        ushort crc = 0xFFFF;
        foreach (byte b in bytes)
        {
            crc ^= (ushort)(b << 8);
            for (int bit = 0; bit < 8; bit++)
            {
                if ((crc & 0x8000) != 0)
                {
                    crc = (ushort)((crc << 1) ^ 0x1021);
                }
                else
                {
                    crc = (ushort)(crc << 1);
                }
            }
        }

        return crc;
    }
}
