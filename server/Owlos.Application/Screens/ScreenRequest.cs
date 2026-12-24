namespace Owlos.Application;

/// <summary>PUT /api/things/{id}/screens/{device}: the dashboard it shows (null: the clock) and where the display is (an IANA time zone; empty keeps it).</summary>
public sealed record ScreenRequest(Guid? DashboardId, string? TimeZone);
