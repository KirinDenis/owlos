namespace Owlos.Application;

/// <summary>PUT /api/dashboards/{id} {name, columns, tiles}: the whole dashboard, as the person saved it.</summary>
public sealed record DashboardRequest(string? Name, int? Columns, IReadOnlyList<TileRequest>? Tiles);
