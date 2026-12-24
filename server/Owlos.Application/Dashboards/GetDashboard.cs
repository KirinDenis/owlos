using Owlos.Domain;

namespace Owlos.Application;

/// <summary>GET /api/dashboards/{id}: one of mine with its tiles; the values come from the controllers' own calls and the live stream.</summary>
public sealed class GetDashboard
{
    private readonly IDashboards _dashboards;

    public GetDashboard(IDashboards dashboards)
    {
        _dashboards = dashboards;
    }

    public async Task<Result<DashboardView>> Handle(Authed me, Guid id)
    {
        Dashboard? d = await DashboardViews.Mine(_dashboards, me, id);
        return d is null ? DashboardViews.NoSuchDashboard : Result<DashboardView>.Success(DashboardView.Of(d));
    }
}
