using Owlos.Domain;

namespace Owlos.Application;

/// <summary>What DashboardCheck makes of a request: the dashboard to keep, or the first problem (a sentence for the person).</summary>
public sealed record DashboardChecked(string? Problem, string Name, int Columns, IReadOnlyList<DashboardTile> Tiles)
{
    public bool Ok => Problem is null;

    public static DashboardChecked Refused(string problem) => new(problem, "", 0, Array.Empty<DashboardTile>());
}
