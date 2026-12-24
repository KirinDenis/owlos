namespace Owlos.Application;

/// <summary>
/// A history on a screen a controller draws itself (docs/PROTOCOL.md 8.3):
/// the tile's place in the layout, whether it is a bool's, its span cut into
/// Steps whole steps of the clock ending at End, and the steps with readings
/// (ReadingStep.Step their number from the oldest).
/// </summary>
public sealed record TileHistory(int Tile, bool Bool, int Span, int Steps, DateTimeOffset End, IReadOnlyList<ReadingStep> Points);
