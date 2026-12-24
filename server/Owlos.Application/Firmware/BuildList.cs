namespace Owlos.Application;

/// <summary>
/// GET /api/things/{id}/builds: whether this server builds (Why it does not, when not), and the controller's last builds,
/// newest first (ListBuilds) - and its firmware over the air (docs/PROTOCOL.md 12): Signer, this server's - the
/// panel gives it to the controller over USB; Air, the controller takes this server's firmware over the air (its HELLO
/// names the same signer); Update, the last firmware sent to it so, null when none was.
/// </summary>
public sealed record BuildList(bool Can, string Why, IReadOnlyList<BuildView> Builds, string Signer, bool Air, UpdateView? Update);
