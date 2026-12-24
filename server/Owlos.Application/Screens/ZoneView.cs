namespace Owlos.Application;

/// <summary>
/// A time zone this server knows: its name as its system says it (an IANA
/// name on Linux, "Europe/Bratislava"; Windows' own on Windows, "Central
/// Europe Standard Time"), its standard offset from UTC, and its offsets in
/// January and in July - all in minutes. By the two the panel finds the
/// browser's own time among them when the names differ.
/// </summary>
public sealed record ZoneView(string Id, int Offset, int January, int July);
