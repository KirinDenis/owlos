namespace Owlos.Application;

/// <summary>
/// A display as the panel shows it: whose controller and which device, its
/// size, what it shows (a dashboard, or the clock when DashboardId is null)
/// and where (TimeZone; TimeZoneKnown false: this server does not know that
/// zone and draws its clock in UTC), and how its picture stands (State, see
/// ScreenViews.State). Picture is the CRC32 of the latest picture drawn, as
/// 8 hex digits ("" when none yet): the preview's address changes with it.
/// DrawnBy: "controller" when the controller draws the screen itself, from
/// the layout its firmware was built with (docs/PROTOCOL.md 8), else
/// "server"; Rebuild: its firmware holds another layout of this screen - the
/// server draws it until the controller is built again. Twin, for a screen
/// the controller draws: the version of what the panel's twin draws it from
/// (GetScreenTwin) - the wiring, the layout, its settings and what the server
/// sends for it, each by its CRC32 - which changes when one of them does, not
/// with the controller's own values (those come with the live events); "" when
/// the server draws the screen.
/// </summary>
public sealed record ScreenView(Guid ThingId, string ThingName, bool Online, string Device, string Title, string Driver, string DriverTitle,
                                int Width, int Height, bool Round, bool Mono, Guid? DashboardId, string TimeZone, bool TimeZoneKnown, string State,
                                string Picture, DateTimeOffset? DrawnAt, int? Bytes, DateTimeOffset? ShownSince, string DrawnBy, bool Rebuild,
                                string Twin);
