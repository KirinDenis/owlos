namespace Owlos.Application;

/// <summary>
/// What a display shows, as its controller says it (its PING, a transfer it
/// kept): the frame's CRC32 and since when. Problem: the controller would not
/// take the last picture ("too_big", "unusable"); empty when none.
/// </summary>
public sealed record ShownScreen(uint Crc, DateTimeOffset Since, string Problem);
