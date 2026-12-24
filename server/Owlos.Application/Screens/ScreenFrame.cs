namespace Owlos.Application;

/// <summary>A picture as the display takes it (docs/PROTOCOL.md 8): its size, the frame's bytes and their CRC32 (the PING says it back).</summary>
public sealed record ScreenFrame(int Width, int Height, byte[] Bytes, uint Crc);
