namespace Owlos.Application;

/// <summary>
/// One tile's settings on a controller's own screen (docs/PROTOCOL.md 8): its
/// title as it is drawn, where its value comes from (TileSource) - for its
/// own value, the device's id and the value's name - a gauge's ends and a
/// graph's span in hours.
/// </summary>
public sealed record TileSetting(string Title, byte Source, string Device, string Name, float Min, float Max, ushort Hours);
