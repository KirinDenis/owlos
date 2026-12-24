namespace Owlos.Application;

/// <summary>
/// A display as the panel shows it: whose controller and which device, its
/// size, what it shows (a dashboard, or the clock when DashboardId is null)
/// and where (TimeZone; TimeZoneKnown false: this server does not know that
/// zone and draws its clock in UTC), and how its picture stands (State, see
/// ScreenViews.State). Picture is the CRC32 of the latest picture drawn, as
/// 8 hex digits ("" when none yet): the preview's address changes with it.
/// </summary>
public sealed record ScreenView(Guid ThingId, string ThingName, bool Online, string Device, string Title, string Driver, string DriverTitle,
                                int Width, int Height, bool Round, bool Mono, Guid? DashboardId, string TimeZone, bool TimeZoneKnown, string State,
                                string Picture, DateTimeOffset? DrawnAt, int? Bytes, DateTimeOffset? ShownSince);
