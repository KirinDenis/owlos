namespace Owlos.Application;

/// <summary>GET /api/dashboards: mine, by name - the panel's side bar lists them.</summary>
public sealed class ListDashboards
{
    private readonly IDashboards _dashboards;

    public ListDashboards(IDashboards dashboards)
    {
        _dashboards = dashboards;
    }

    public async Task<Result<IReadOnlyList<DashboardView>>> Handle(Authed me)
    {
        List<DashboardView> views = (await _dashboards.ListOf(me.User.Id)).Select(DashboardView.Of).ToList();
        return Result<IReadOnlyList<DashboardView>>.Success(views);
    }
}
