using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// A firmware build as the panel shows it (FirmwareBuild). Ahead: the builds that go before a queued one,
/// the one being built among them. The files - manifest.json and its parts - are at /api/builds/{id}/
/// once it is done; its log at /api/builds/{id}/log.
/// </summary>
public sealed record BuildView(Guid Id, Guid Thing, string Chip, string Version, BuildState State, bool Cached, long Size, string Error,
                               string Commit, bool Dirty, int Ahead, DateTimeOffset Created, DateTimeOffset? Started, DateTimeOffset? Finished)
{
    public static BuildView Of(FirmwareBuild b, IReadOnlyList<FirmwareBuild> unfinished)
    {
        int ahead = b.State == BuildState.Queued ? unfinished.Count(u => u.Id != b.Id && u.Created <= b.Created) : 0;
        return new BuildView(b.Id, b.ThingId, b.Chip, b.Version, b.State, b.Cached, b.Size, b.Error, b.Commit, b.Dirty, ahead,
                             b.Created, b.Started, b.Finished);
    }
}
