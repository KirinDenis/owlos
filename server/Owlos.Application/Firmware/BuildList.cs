namespace Owlos.Application;

/// <summary>GET /api/things/{id}/builds: whether this server builds (Why it does not, when not), and the controller's last builds, newest first.</summary>
public sealed record BuildList(bool Can, string Why, IReadOnlyList<BuildView> Builds);
