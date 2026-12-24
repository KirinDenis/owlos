using Owlos.Domain;

namespace Owlos.Application;

/// <summary>What the dashboard handlers share: a dashboard of mine, or "not found" (another person's is not found either).</summary>
public static class DashboardViews
{
    public static readonly Error NoSuchDashboard = new(Errors.NotFound, "There is no such dashboard.");

    public static readonly Error TooMany = new(Errors.TooMany, $"A person has {Dashboard.MaxPerPerson} dashboards at most: delete one first.");

    public static Error Bad(string problem) => new(Errors.BadDashboard, problem);

    public static async Task<Dashboard?> Mine(IDashboards dashboards, Authed me, Guid id)
    {
        Dashboard? d = await dashboards.ById(id);
        return d is not null && d.OwnerId == me.User.Id ? d : null;
    }

    /// <summary>Tells the person's other pages (a tablet on the wall) and the screens that the dashboard changed.</summary>
    public static void Tell(Accounts accounts, Guid ownerId, Guid dashboardId, string what) =>
        accounts.Live.Publish(new LiveEvent(LiveKind.Dashboard, ownerId, Guid.Empty, "", what, dashboardId.ToString(), accounts.Now));
}
