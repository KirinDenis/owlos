using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// PUT /api/dashboards/{id} {name, columns, tiles}: the whole dashboard, kept
/// only when it keeps the rules (DashboardCheck) - else 400 bad_dashboard with
/// the first problem. Every tile's value must be one of my controllers' now.
/// </summary>
public sealed class SaveDashboard
{
    private readonly Accounts _accounts;
    private readonly IDashboards _dashboards;
    private readonly ThingsOptions _options;

    public SaveDashboard(Accounts accounts, IDashboards dashboards, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _dashboards = dashboards;
        _options = options.Value;
    }

    public async Task<Result<DashboardView>> Handle(Authed me, Guid id, DashboardRequest r)
    {
        Dashboard? d = await DashboardViews.Mine(_dashboards, me, id);
        if (d is null)
        {
            return DashboardViews.NoSuchDashboard;
        }

        Dictionary<Guid, Thing> things = (await _accounts.Things.ListOf(me.User.Id)).ToDictionary(t => t.Id);
        ILookup<Guid, ThingProperty> properties = (await _accounts.Things.PropertiesOf(me.User.Id)).ToLookup(p => p.ThingId);
        DashboardChecked c = DashboardCheck.Check(r, things, properties, _options.KeepReadingsDays * 24);
        if (!c.Ok)
        {
            return DashboardViews.Bad(c.Problem!);
        }

        d.Change(c.Name, c.Columns, c.Tiles, _accounts.Now);
        await _dashboards.Update(d);
        DashboardViews.Tell(_accounts, me.User.Id, d.Id, "saved");
        return Result<DashboardView>.Success(DashboardView.Of(d));
    }
}
