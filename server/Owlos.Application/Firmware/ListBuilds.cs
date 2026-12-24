using Owlos.Domain;

namespace Owlos.Application;

/// <summary>GET /api/things/{id}/builds: whether this server builds firmware, and my controller's last builds, newest first.</summary>
public sealed class ListBuilds
{
    public const int Shown = 10;

    private readonly Accounts _accounts;
    private readonly IFirmwareBuilds _builds;
    private readonly IFirmwareBuilder _builder;

    public ListBuilds(Accounts accounts, IFirmwareBuilds builds, IFirmwareBuilder builder)
    {
        _accounts = accounts;
        _builds = builds;
        _builder = builder;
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

        return Result<BuildList>.Success(new BuildList(unable is null, unable ?? "", views));
    }
}
