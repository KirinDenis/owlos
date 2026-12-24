using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// GET /api/things/{id}/builds: whether this server builds firmware, my controller's last builds, newest first, and how it
/// stands with firmware over the air: this server's signer, whether it takes it, the last firmware sent to it.
/// </summary>
public sealed class ListBuilds
{
    public const int Shown = 10;

    private readonly Accounts _accounts;
    private readonly IFirmwareBuilds _builds;
    private readonly IFirmwareBuilder _builder;
    private readonly IFirmwareUpdates _updates;
    private readonly FirmwareSigner _signer;

    public ListBuilds(Accounts accounts, IFirmwareBuilds builds, IFirmwareBuilder builder, IFirmwareUpdates updates, FirmwareSigner signer)
    {
        _accounts = accounts;
        _builds = builds;
        _builder = builder;
        _updates = updates;
        _signer = signer;
    }

    public async Task<Result<BuildList>> Handle(Authed me, Guid id)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        string? unable = _builder.Unable();
        IReadOnlyList<FirmwareBuild> unfinished = await _builds.Unfinished();
        List<BuildView> views = new List<BuildView>();
        foreach (FirmwareBuild b in await _builds.Of(t.Id, Shown))
        {
            views.Add(BuildView.Of(b, unfinished));
        }

        FirmwareUpdate? last = await _updates.LastOf(t.Id);
        return Result<BuildList>.Success(new BuildList(unable is null, unable ?? "", views, _signer.Fingerprint, t.Signer == _signer.Fingerprint,
                                                       last is null ? null : UpdateView.Of(last)));
    }
}
