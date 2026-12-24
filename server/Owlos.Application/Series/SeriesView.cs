namespace Owlos.Application;

/// <summary>
/// One number's history in even steps, oldest first. A step with no reading
/// has no point: the controller was offline, or the device did not answer -
/// the graph shows the gap rather than a line across it.
/// </summary>
public sealed record SeriesView(string Driver, string Name, string Type, string Unit, IReadOnlyList<SeriesPoint> Points);
