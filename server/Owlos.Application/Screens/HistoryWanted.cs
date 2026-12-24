namespace Owlos.Application;

/// <summary>
/// A tile of a screen a controller draws itself that shows a history: whose
/// value (the controller, the device, the value), whether it is a bool's,
/// and its span in hours cut into Steps.
/// </summary>
public sealed record HistoryWanted(int Tile, Guid ThingId, string Driver, string Name, bool Bool, int Hours, int Steps);
