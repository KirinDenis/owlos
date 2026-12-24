namespace Owlos.Application;

/// <summary>POST /api/dashboards {name}: a new dashboard, empty.</summary>
public sealed record NewDashboardRequest(string? Name);
