namespace Owlos.Protocol;

/// <summary>In a PING: the frame one display shows, by its CRC32 (0: none yet).</summary>
public sealed record FrameShown(byte Device, uint Crc);
