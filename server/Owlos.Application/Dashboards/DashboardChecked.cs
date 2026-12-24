using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// What DashboardCheck makes of a request: the dashboard to keep, or the first problem (a sentence for the
/// person). Gone: when the check keeps the tiles whose value is gone (a draft), the first of them, said as
/// Problem would say it; null when there is none.
/// </summary>
public sealed record DashboardChecked(string? Problem, string Name, int Columns, IReadOnlyList<DashboardTile> Tiles, string? Gone = null)
{
    public bool Ok => Problem is null;

    public static DashboardChecked Refused(string problem) => new(problem, "", 0, Array.Empty<DashboardTile>());
}
