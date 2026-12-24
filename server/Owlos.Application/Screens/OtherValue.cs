using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// The value of another controller on a tile of a screen a controller draws
/// itself (docs/PROTOCOL.md 8.2): the tile's place in the layout, how the
/// value stands (OtherState), its type, name and unit, the value as the
/// server writes it, and when its controller reported it.
/// </summary>
public sealed record OtherValue(int Tile, byte State, PropertyType Type, string Name, string Unit, string Value, DateTimeOffset At);
