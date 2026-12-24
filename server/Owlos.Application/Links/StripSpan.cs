namespace Owlos.Application;

/// <summary>
/// One time a controller was online, cut to the strip's window: from, to, and
/// whether it began with a restart inside the window - Fault when that restart
/// was not chosen (a crash, a watchdog, a brownout).
/// </summary>
public sealed record StripSpan(DateTimeOffset From, DateTimeOffset To, bool Restarted, bool Fault);
