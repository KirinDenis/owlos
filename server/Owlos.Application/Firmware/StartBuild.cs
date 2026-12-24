using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// POST /api/things/{id}/builds: a firmware of my controller, built by the server (docs/ARCHITECTURE.md
/// 11.4) - the OWLOS firmware for its chip, with its displays' screens built in. Nothing of the person's
/// becomes code: the screens go in as bytes the firmware's own C reads (11.5). Inputs built before give
/// that firmware at once; else the build waits for the server's builder. A person has one build on its
/// way at a time and Firmware:PerDay in 24 hours, so the server is no anonymous factory.
/// </summary>
public sealed class StartBuild
{
    public static readonly Error NoChip =
        new(Errors.Conflict, "Its chip is not known yet: choose it in its settings, or let it come online once.");

    public static readonly Error NoScreens =
        new(Errors.Conflict, "It has no screen to build in: show a dashboard on one of its displays first. Without one, the panel's own firmware is the same.");

    public static readonly Error OnItsWay = new(Errors.Conflict, "A build of yours is on its way already: wait for it.");

    public static readonly Error Busy =
        new(Errors.RateLimited, "The server has many builds waiting: try again in a while.", TimeSpan.FromMinutes(5));

    public static Error TooMany(int perDay) =>
        new(Errors.RateLimited, $"{perDay} builds in 24 hours at most: try again later.", TimeSpan.FromHours(1));

    private readonly Accounts _accounts;
    private readonly Catalog _catalog;
    private readonly GetScreenBuild _screens;
    private readonly IFirmwareBuilds _builds;
    private readonly IFirmwareBuilder _builder;
    private readonly FirmwareQueue _queue;
    private readonly LiveHub _live;
    private readonly FirmwareOptions _options;

    public StartBuild(Accounts accounts, Catalog catalog, GetScreenBuild screens, IFirmwareBuilds builds, IFirmwareBuilder builder,
                      FirmwareQueue queue, LiveHub live, IOptions<FirmwareOptions> options)
    {
        _accounts = accounts;
        _catalog = catalog;
        _screens = screens;
        _builds = builds;
        _builder = builder;
        _queue = queue;
        _live = live;
        _options = options.Value;
    }

    public async Task<Result<BuildView>> Handle(Authed me, Guid id)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        string? unable = _builder.Unable();
        if (unable is not null)
        {
            return new Error(Errors.NoBuilds, unable);
        }

        CatalogChip? chip = _catalog.Chip(t.Chip);
        if (chip is null || chip.Partner)
        {
            return NoChip;
        }

        Result<string> screens = await _screens.Header(me, id);
        if (!screens.Ok)
        {
            return screens.Error == GetScreenBuild.NoScreens ? NoScreens : screens.Error!;
        }

        DateTimeOffset now = _accounts.Now;
        FirmwareInputs inputs = _builder.Take(chip.Id, screens.Value!);
        FirmwareBuild build = FirmwareBuild.Queue(Guid.NewGuid(), me.User.Id, t.Id, chip.Id, inputs.Key, inputs.Version, inputs.Commit,
                                                  inputs.Dirty, now);
        IReadOnlyList<FirmwareBuild> unfinished = await _builds.Unfinished();
        if (_builder.Kept(inputs.Key) is long size)
        {
            build.TakeKept(size, now);
            await _builds.Add(build);
            _builder.Say(build.Id, $"Built before with the same inputs: firmware {build.Version} for the {chip.Title}, nothing compiled.");
            FirmwareQueue.Tell(_live, build, now);
            return Result<BuildView>.Success(BuildView.Of(build, unfinished));
        }

        if (unfinished.Any(b => b.OwnerId == me.User.Id))
        {
            return OnItsWay;
        }

        if (unfinished.Count >= _options.Queue)
        {
            return Busy;
        }

        if (await _builds.CountSince(me.User.Id, now - TimeSpan.FromDays(1)) >= _options.PerDay)
        {
            return TooMany(_options.PerDay);
        }

        await _builds.Add(build);
        _builder.Say(build.Id, $"Firmware {build.Version} for the {chip.Title}, with the screens of {t.Name}: waiting for the server's builder.");
        FirmwareQueue.Tell(_live, build, now);
        _queue.Wake();
        return Result<BuildView>.Success(BuildView.Of(build, [.. unfinished, build]));
    }
}
