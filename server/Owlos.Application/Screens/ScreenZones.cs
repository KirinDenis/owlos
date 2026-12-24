using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// Time zones by the names this server's system knows them by: IANA names
/// ("Europe/Bratislava") on Linux, from its tzdata; on Windows its own
/// ("Central Europe Standard Time"), as a server running with invariant
/// culture data has no IANA names there. The panel offers the zones of this
/// list (All), so a display keeps a zone its server honours; a zone no longer
/// known (the data moved to another system) is drawn in UTC, and the panel
/// says so.
/// </summary>
public static class ScreenZones
{
    /// <summary>
    /// The shape of a zone's name, before it is looked up: letters, digits,
    /// spaces and / _ - + . ( ) - never "..", nor a "/" or a space at its
    /// start - at most Screen.MaxTimeZone.
    /// </summary>
    public static bool LooksRight(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > Screen.MaxTimeZone || name.Contains("..", StringComparison.Ordinal)
            || name[0] == '/' || name[0] == ' ' || name[^1] == ' ')
        {
            return false;
        }

        foreach (char c in name)
        {
            bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')
                      || c == '/' || c == '_' || c == '-' || c == '+' || c == ' ' || c == '.' || c == '(' || c == ')';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Every zone this server knows: UTC first, then by their standard offset and name; with their offsets in January and July of this year.</summary>
    public static IReadOnlyList<ZoneView> All(DateTimeOffset now)
    {
        DateTimeOffset january = new DateTimeOffset(now.Year, 1, 15, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset july = new DateTimeOffset(now.Year, 7, 15, 12, 0, 0, TimeSpan.Zero);
        List<ZoneView> zones = new List<ZoneView> { new ZoneView(Screen.DefaultTimeZone, 0, 0, 0) };
        IEnumerable<TimeZoneInfo> known = TimeZoneInfo.GetSystemTimeZones()
            .Where(z => LooksRight(z.Id) && z.Id != Screen.DefaultTimeZone)
            .OrderBy(z => z.BaseUtcOffset)
            .ThenBy(z => z.Id, StringComparer.Ordinal);
        foreach (TimeZoneInfo z in known)
        {
            zones.Add(new ZoneView(z.Id, Minutes(z.BaseUtcOffset), Minutes(z.GetUtcOffset(january)), Minutes(z.GetUtcOffset(july))));
        }

        return zones;
    }

    private static int Minutes(TimeSpan offset) => (int)offset.TotalMinutes;

    /// <summary>The zone of that name, or null when this server does not know it.</summary>
    public static TimeZoneInfo? Find(string name)
    {
        if (name == Screen.DefaultTimeZone)
        {
            return TimeZoneInfo.Utc;
        }

        if (!LooksRight(name))
        {
            return null;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(name);
        }
        catch (TimeZoneNotFoundException)
        {
            return null;
        }
        catch (InvalidTimeZoneException)
        {
            return null;
        }
    }

    /// <summary>The zone, or UTC when this server does not know it.</summary>
    public static TimeZoneInfo Of(string name) => Find(name) ?? TimeZoneInfo.Utc;
}
