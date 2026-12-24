namespace Owlos.Application;

/// <summary>
/// One tile as the panel sends it (PUT /api/dashboards/{id}): its kind
/// (Domain.TileKind), its place on the grid (X, Y from 0; W, H cells), its
/// title, and for a tile that shows a value the controller (Thing) and the
/// value's Driver and Name; Min and Max for a gauge, Hours for a graph.
/// </summary>
public sealed record TileRequest(string? Kind, int X, int Y, int W, int H, string? Title, Guid? Thing, string? Driver, string? Name,
                                 double? Min, double? Max, int? Hours);
