using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// The server's firmware builds, one at a time and oldest first (docs/ARCHITECTURE.md 11.4): the background
/// worker (Owlos.Server's FirmwareWorker) calls RunNext while builds wait, then sleeps until Wake. A build
/// is built from the sources as they are when its turn comes, under their key; one whose inputs were built
/// while it waited takes that firmware, and nothing is compiled. Each change of a
/// build's state goes to its owner's live pages (LiveKind.Build).
/// </summary>
public sealed class FirmwareQueue
{
    private readonly IFirmwareBuilds _builds;
    private readonly IFirmwareBuilder _builder;
    private readonly IClock _clock;
    private readonly LiveHub _live;
    private readonly SemaphoreSlim _wake = new SemaphoreSlim(0, 1);

    public FirmwareQueue(IFirmwareBuilds builds, IFirmwareBuilder builder, IClock clock, LiveHub live)
    {
        _builds = builds;
        _builder = builder;
        _clock = clock;
        _live = live;
    }

    /// <summary>A build was queued: the worker looks now.</summary>
    public void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // woken already
        }
    }

    /// <summary>Until Wake, or at most that long.</summary>
    public async Task Sleep(TimeSpan most, CancellationToken stop)
    {
        await _wake.WaitAsync(most, stop);
    }

    /// <summary>At the start: the builds the server stopped in the middle of wait again, from the start. How many.</summary>
    public async Task<int> Recover()
    {
        int n = 0;
        foreach (FirmwareBuild b in await _builds.Unfinished())
        {
            if (b.State == BuildState.Running)
            {
                b.Requeue();
                await _builds.Save(b);
                _builder.Say(b.Id, "The server stopped during this build: it waits to be built again.");
                n++;
            }
        }

        return n;
    }

    /// <summary>Builds the oldest waiting build; false when none waits. The server stopping throws, and leaves that build running for Recover.</summary>
    public async Task<bool> RunNext(CancellationToken stop)
    {
        FirmwareBuild? next = (await _builds.Unfinished()).FirstOrDefault(b => b.State == BuildState.Queued);
        if (next is null)
        {
            return false;
        }

        // Built from the sources as they are now: under their key and version, as the firmware will say it is.
        FirmwareInputs? now = _builder.Again(next);
        if (now is not null && now.Key != next.Key)
        {
            next.Retake(now.Key, now.Version, now.Commit, now.Dirty);
            _builder.Say(next.Id, $"The sources changed while this build waited: it is built from them as they are now, firmware {next.Version}.");
        }

        long? kept = _builder.Kept(next.Key);
        if (kept is long size)
        {
            _builder.Say(next.Id, $"The same inputs were built while this build waited: firmware {next.Version}, nothing compiled.");
            next.TakeKept(size, _clock.UtcNow);
            await Saved(next);
            return true;
        }

        next.Start(_clock.UtcNow);
        await Saved(next);
        BuildOutcome outcome = await _builder.Build(next, stop);
        if (outcome.Ok)
        {
            next.Finish(outcome.Size, _clock.UtcNow);
        }
        else
        {
            next.Fail(outcome.Error, _clock.UtcNow);
        }

        await Saved(next);
        return true;
    }

    private async Task Saved(FirmwareBuild b)
    {
        await _builds.Save(b);
        Tell(_live, b, _clock.UtcNow);
    }

    /// <summary>The build's new state, for its owner's live pages.</summary>
    public static void Tell(LiveHub live, FirmwareBuild b, DateTimeOffset now)
    {
        live.Publish(new LiveEvent(LiveKind.Build, b.OwnerId, b.ThingId, "", b.Id.ToString(), StateWord(b.State), now));
    }

    /// <summary>The state as the API spells it: queued, running, done, failed.</summary>
    public static string StateWord(BuildState s) => s switch
    {
        BuildState.Running => "running",
        BuildState.Done => "done",
        BuildState.Failed => "failed",
        _ => "queued",
    };
}
