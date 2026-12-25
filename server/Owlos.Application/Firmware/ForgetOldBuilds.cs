using Microsoft.Extensions.Options;

namespace Owlos.Application;

/// <summary>
/// The firmware the server built goes once nobody wants it (Maintenance runs this every hour): a built firmware, its screens
/// and the logs once no build has started or taken it for Firmware:KeepDays - unless a build of it waits or runs, or it is
/// going over the air to a controller, which may be offline for longer. A build of it later compiles it again.
/// </summary>
public sealed class ForgetOldBuilds
{
    private readonly IFirmwareBuilds _builds;
    private readonly IFirmwareUpdates _updates;
    private readonly IFirmwareBuilder _builder;
    private readonly IClock _clock;
    private readonly int _keepDays;

    public ForgetOldBuilds(IFirmwareBuilds builds, IFirmwareUpdates updates, IFirmwareBuilder builder, IClock clock, IOptions<FirmwareOptions> options)
    {
        _builds = builds;
        _updates = updates;
        _builder = builder;
        _clock = clock;
        _keepDays = options.Value.KeepDays;
    }

    /// <summary>How many builds, screens and logs went.</summary>
    public async Task<int> Handle()
    {
        DateTimeOffset before = _clock.UtcNow.AddDays(-_keepDays);
        IReadOnlyList<Guid> going = await _updates.Going();
        IReadOnlySet<string> keep = await _builds.KeysInUse(before, going);
        return _builder.Forget(keep, before);
    }
}
