namespace Owlos.Domain;

/// <summary>
/// A firmware the server built for one of a person's controllers (docs/ARCHITECTURE.md 11.4): the OWLOS
/// firmware for the controller's chip with its displays' screens built in. Key names the build's inputs -
/// the sources, the chip, the ESP-IDF version and the screens - so the same inputs are built once: a
/// build that found them built already is Cached, and nothing was compiled for it. Version is what the
/// firmware says it is, in its HELLO and on its console: OWLOS's version, a plus and the key's first
/// IdLength signs ("0.1.0+3fa2c1d09e8b"). Commit is the sources' git commit, Dirty when they differ from
/// it. The record stays while its account does, also after the controller is deleted: who built what (11.5).
/// </summary>
public sealed class FirmwareBuild
{
    /// <summary>The key: SHA-256 in hex.</summary>
    public const int KeyLength = 64;

    /// <summary>The signs of the key a firmware carries in its version.</summary>
    public const int IdLength = 12;

    /// <summary>As a controller's firmware label in its HELLO (40 at most), which the version becomes.</summary>
    public const int MaxVersion = 40;

    /// <summary>The app a build makes, which a controller runs: what goes over the air, and over USB with the rest.</summary>
    public const string AppFile = "owlos.bin";

    public const int MaxCommit = 40;
    public const int MaxError = 300;

    public Guid Id { get; }
    public Guid OwnerId { get; }
    public Guid ThingId { get; }
    public string Chip { get; }
    public string Key { get; private set; }
    public string Version { get; private set; }
    public string Commit { get; private set; }
    public bool Dirty { get; private set; }
    public BuildState State { get; private set; }
    public bool Cached { get; private set; }

    /// <summary>The firmware's own bytes (the app, owlos.bin), once built.</summary>
    public long Size { get; private set; }

    /// <summary>Why it failed, in a line; the log has the rest.</summary>
    public string Error { get; private set; }

    public DateTimeOffset Created { get; }
    public DateTimeOffset? Started { get; private set; }
    public DateTimeOffset? Finished { get; private set; }

    public FirmwareBuild(Guid id, Guid ownerId, Guid thingId, string chip, string key, string version, string commit, bool dirty,
                         BuildState state, bool cached, long size, string error, DateTimeOffset created, DateTimeOffset? started,
                         DateTimeOffset? finished)
    {
        Id = id;
        OwnerId = ownerId;
        ThingId = thingId;
        Chip = chip;
        Key = key;
        Version = version;
        Commit = commit;
        Dirty = dirty;
        State = state;
        Cached = cached;
        Size = size;
        Error = error;
        Created = created;
        Started = started;
        Finished = finished;
    }

    /// <summary>A new build, waiting for the builder.</summary>
    public static FirmwareBuild Queue(Guid id, Guid ownerId, Guid thingId, string chip, string key, string version, string commit,
                                      bool dirty, DateTimeOffset now) =>
        new(id, ownerId, thingId, chip, key, version, commit, dirty, BuildState.Queued, false, 0, "", now, null, null);

    /// <summary>What a firmware of this key carries after OWLOS's version and a plus.</summary>
    public static string IdOf(string key) => key[..IdLength];

    /// <summary>Done or failed: nothing more happens to it.</summary>
    public bool Over => State is BuildState.Done or BuildState.Failed;

    public void Start(DateTimeOffset now)
    {
        State = BuildState.Running;
        Started = now;
    }

    public void Finish(long size, DateTimeOffset now)
    {
        State = BuildState.Done;
        Size = size;
        Finished = now;
    }

    public void Fail(string error, DateTimeOffset now)
    {
        State = BuildState.Failed;
        Error = error.Length > MaxError ? error[..MaxError] : error;
        Finished = now;
    }

    /// <summary>The same inputs were built before: that firmware is this build's, and nothing is compiled.</summary>
    public void TakeKept(long size, DateTimeOffset now)
    {
        State = BuildState.Done;
        Cached = true;
        Size = size;
        Started ??= now;
        Finished = now;
    }

    /// <summary>
    /// Its inputs as the sources stand when it is built (the sources changed while it waited): built from those, under their key
    /// and version - the old key would name a firmware of other sources. Only while it waits.
    /// </summary>
    public void Retake(string key, string version, string commit, bool dirty)
    {
        if (State != BuildState.Queued)
        {
            return;
        }

        Key = key;
        Version = version;
        Commit = commit;
        Dirty = dirty;
    }

    /// <summary>The server stopped while it was being built: it waits again, from the start.</summary>
    public void Requeue()
    {
        State = BuildState.Queued;
        Started = null;
    }
}
