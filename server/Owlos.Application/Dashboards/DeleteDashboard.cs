using Owlos.Domain;

namespace Owlos.Application;

/// <summary>DELETE /api/dashboards/{id}: gone for good; a display that showed it shows the clock.</summary>
public sealed class DeleteDashboard
{
    private readonly Accounts _accounts;
    private readonly IDashboards _dashboards;

    public DeleteDashboard(Accounts accounts, IDashboards dashboards)
    {
        _accounts = accounts;
        _dashboards = dashboards;
    }

    public async Task<Result<Done>> Handle(Authed me, Guid id)
    {
        Dashboard? d = await DashboardViews.Mine(_dashboards, me, id);
        if (d is null)
        {
            return DashboardViews.NoSuchDashboard;
        }

        await _dashboards.Remove(d.Id);
        DashboardViews.Tell(_accounts, me.User.Id, d.Id, "removed");
        return Done.Ok;
    }
}
