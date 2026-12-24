using Owlos.Domain;

namespace Owlos.Application;

/// <summary>A dashboard's tile as the panel gets it: Thing is the controller of the value it shows (none for a text or a clock).</summary>
public sealed record TileView(string Kind, int X, int Y, int W, int H, string Title, Guid? Thing, string Driver, string Name,
                              double? Min, double? Max, int Hours)
{
    public static TileView Of(DashboardTile t) => new(t.Kind, t.X, t.Y, t.W, t.H, t.Title, t.ThingId, t.Driver, t.Name, t.Min, t.Max, t.Hours);
}
