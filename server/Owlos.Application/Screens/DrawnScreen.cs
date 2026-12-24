namespace Owlos.Application;

/// <summary>
/// A picture drawn for a display: whose (the controller, the display device,
/// their owner), the frame, when, what it was drawn from (the dashboard, the
/// time zone) and Shows - the keys of the values and controllers on it
/// (ScreenFrames.ValueKey, ThingKey), whose news draws it again. Clocked:
/// the picture tells the time (a clock, the age of a value whose controller
/// is offline), so it is drawn again at each new minute.
/// </summary>
public sealed record DrawnScreen(Guid ThingId, string DeviceId, Guid OwnerId, ScreenFrame Frame, DateTimeOffset At, Guid? DashboardId, string TimeZone,
                                 IReadOnlySet<string> Shows, bool Clocked);
