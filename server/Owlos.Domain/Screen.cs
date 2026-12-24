namespace Owlos.Domain;

/// <summary>
/// What a display shows (docs/ARCHITECTURE.md 8): one of the person's
/// dashboards, drawn by the server at the display's size and sent to the
/// controller the display is wired to. The display is a device of that
/// controller's wiring (DeviceId); no dashboard: the display shows the clock.
/// TimeZone is where the display is (an IANA name, "Europe/Bratislava"): its
/// clock and its graphs' hours are that place's.
/// </summary>
public sealed class Screen
{
    public const string DefaultTimeZone = "UTC";
    public const int MaxTimeZone = 64;

    public Guid ThingId { get; }
    public string DeviceId { get; }
    public Guid? DashboardId { get; private set; }
    public string TimeZone { get; private set; }
    public DateTimeOffset Updated { get; private set; }

    public Screen(Guid thingId, string deviceId, Guid? dashboardId, string timeZone, DateTimeOffset updated)
    {
        ThingId = thingId;
        DeviceId = deviceId;
        DashboardId = dashboardId;
        TimeZone = timeZone;
        Updated = updated;
    }

    public void Show(Guid? dashboardId, string timeZone, DateTimeOffset now)
    {
        DashboardId = dashboardId;
        TimeZone = timeZone;
        Updated = now;
    }
}
