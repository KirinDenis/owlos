namespace Owlos.Application;

/// <summary>
/// A display's clock as its controller keeps it (docs/PROTOCOL.md 8): the
/// zone's offset from UTC now, in seconds, when it changes next (Unix ms; 0
/// when it does not change in the coming year) and the offset from then on -
/// so a controller cut off from the server still turns its clock at the
/// change.
/// </summary>
public sealed record ZoneClock(int Offset, long Change, int After)
{
    /// <summary>The zone's offsets as they stand at now, its next change found to the second.</summary>
    public static ZoneClock Of(TimeZoneInfo zone, DateTimeOffset now)
    {
        DateTimeOffset at = new DateTimeOffset(now.UtcDateTime.AddTicks(-(now.UtcDateTime.Ticks % TimeSpan.TicksPerSecond)), TimeSpan.Zero);
        TimeSpan offset = zone.GetUtcOffset(at);
        DateTimeOffset before = at;
        for (int day = 1; day <= 366; day++)
        {
            DateTimeOffset next = at.AddDays(day);
            TimeSpan then = zone.GetUtcOffset(next);
            if (then == offset)
            {
                before = next;
                continue;
            }

            // the change lies between before and next: halve the gap down to a second
            DateTimeOffset low = before;
            DateTimeOffset high = next;
            while ((high - low).TotalSeconds > 1)
            {
                DateTimeOffset middle = low.AddSeconds(Math.Floor((high - low).TotalSeconds / 2));
                if (zone.GetUtcOffset(middle) == offset)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            return new ZoneClock(Seconds(offset), high.ToUnixTimeMilliseconds(), Seconds(then));
        }

        return new ZoneClock(Seconds(offset), 0, Seconds(offset));
    }

    private static int Seconds(TimeSpan offset) => (int)offset.TotalSeconds;
}
