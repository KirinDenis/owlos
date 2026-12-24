using Owlos.Domain;

namespace Owlos.Application;

/// <summary>A dashboard as the panel gets it: its grid (Columns wide, Rows the tiles take) and its tiles in reading order.</summary>
public sealed record DashboardView(Guid Id, string Name, int Columns, int Rows, IReadOnlyList<TileView> Tiles, DateTimeOffset Created, DateTimeOffset Updated)
{
    public static DashboardView Of(Dashboard d) =>
        new(d.Id, d.Name, d.Columns, d.Rows, d.Tiles.OrderBy(t => t.Y).ThenBy(t => t.X).Select(TileView.Of).ToList(), d.Created, d.Updated);
}
