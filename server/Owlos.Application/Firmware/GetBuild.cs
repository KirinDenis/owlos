using System.Text.RegularExpressions;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// One of my firmware builds: GET /api/builds/{id} - how it stands; GET /api/builds/{id}/{file} - once it
/// is done, its manifest.json and its parts, which the panel writes to the controller over USB (the same
/// shape as the panel's own firmware, server/web/firmware/CHIP/); GET /api/builds/{id}/log - what it
/// said. Another person's build is not found, as a controller is.
/// </summary>
public sealed partial class GetBuild
{
    public static readonly Error NoSuchBuild = new(Errors.NotFound, "You have no such build.");
    public static readonly Error NotBuilt = new(Errors.NotFound, "That build has no firmware: it is not done.");
    public static readonly Error NoSuchFile = new(Errors.NotFound, "That build has no such file.");

    private readonly IFirmwareBuilds _builds;
    private readonly IFirmwareBuilder _builder;

    public GetBuild(IFirmwareBuilds builds, IFirmwareBuilder builder)
    {
        _builds = builds;
        _builder = builder;
    }

    /// <summary>My build, or null - also for someone else's.</summary>
    public async Task<FirmwareBuild?> Mine(Authed me, Guid id)
    {
        FirmwareBuild? b = await _builds.ById(id);
        return b is not null && b.OwnerId == me.User.Id ? b : null;
    }

    public async Task<Result<BuildView>> Handle(Authed me, Guid id)
    {
        FirmwareBuild? b = await Mine(me, id);
        if (b is null)
        {
            return NoSuchBuild;
        }

        return Result<BuildView>.Success(BuildView.Of(b, b.Over ? [] : await _builds.Unfinished()));
    }

    /// <summary>A file of my finished build, as a path: manifest.json or a part it names.</summary>
    public async Task<Result<string>> File(Authed me, Guid id, string name)
    {
        FirmwareBuild? b = await Mine(me, id);
        if (b is null)
        {
            return NoSuchBuild;
        }

        if (b.State != BuildState.Done)
        {
            return NotBuilt;
        }

        string? path = FileName().IsMatch(name) ? _builder.FileOf(b.Key, name) : null;
        return path is null ? NoSuchFile : Result<string>.Success(path);
    }

    /// <summary>A piece of my build's log, from that byte on.</summary>
    public async Task<Result<(FirmwareBuild Build, BuildLogPart Part)>> Log(Authed me, Guid id, long from, int max)
    {
        FirmwareBuild? b = await Mine(me, id);
        if (b is null)
        {
            return NoSuchBuild;
        }

        return Result<(FirmwareBuild Build, BuildLogPart Part)>.Success((b, _builder.Log(b.Id, Math.Max(0, from), max)));
    }

    // a file's name alone: no folder, no way up
    [GeneratedRegex("^[a-z0-9_-]{1,40}(\\.[a-z0-9_-]{1,20})?\\.(bin|json)$")]
    private static partial Regex FileName();
}
