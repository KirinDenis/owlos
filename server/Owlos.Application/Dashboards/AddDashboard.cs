using Owlos.Domain;

namespace Owlos.Application;

/// <summary>POST /api/dashboards {name}: a new, empty dashboard of Dashboard.DefaultColumns columns - at most Dashboard.MaxPerPerson.</summary>
public sealed class AddDashboard
{
    private readonly Accounts _accounts;
    private readonly IDashboards _dashboards;

    public AddDashboard(Accounts accounts, IDashboards dashboards)
    {
        _accounts = accounts;
        _dashboards = dashboards;
    }

    public async Task<Result<DashboardView>> Handle(Authed me, NewDashboardRequest r)
    {
        if (!DisplayName.TryNormalize(r.Name, "", out string name) || name.Length == 0)
        {
            return DashboardViews.Bad($"The dashboard's name: 1 to {DisplayName.MaxLength} characters.");
        }

        if (await _dashboards.CountOf(me.User.Id) >= Dashboard.MaxPerPerson)
        {
            return DashboardViews.TooMany;
        }

        Dashboard d = Dashboard.Make(_accounts.NewId(), me.User.Id, name, Dashboard.DefaultColumns, Array.Empty<DashboardTile>(), _accounts.Now);
        await _dashboards.Add(d);
        DashboardViews.Tell(_accounts, me.User.Id, d.Id, "saved");
        return Result<DashboardView>.Success(DashboardView.Of(d));
    }
}
