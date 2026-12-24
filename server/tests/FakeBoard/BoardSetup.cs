namespace Owlos.FakeBoard;

/// <summary>What a board says of itself in its HELLO: the chip, the firmware, a label, its MAC, the largest packet it takes.</summary>
public sealed record BoardSetup(string Chip, string Firmware, string Board, byte[] Mac, ushort Mtu)
{
    public static BoardSetup Esp32(byte last) => new("esp32", "0.1.0-fake", "fake board", new byte[] { 0x02, 0x0F, 0xA4, 0x00, 0x00, last }, 1400);
}
