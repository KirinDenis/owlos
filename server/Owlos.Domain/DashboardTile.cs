namespace Owlos.Domain;

/// <summary>
/// One tile of a dashboard: what it shows (TileKind), where (column X, row Y,
/// W columns wide, H rows high, from 0), its title, and the value it shows -
/// a controller's id and the value's device and name. Min and Max are a
/// gauge's ends; Hours is a graph's span.
/// </summary>
public sealed record DashboardTile(string Kind, int X, int Y, int W, int H, string Title, Guid? ThingId, string Driver, string Name,
                                   double? Min, double? Max, int Hours);
