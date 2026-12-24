namespace Owlos.Domain;

/// <summary>
/// A firmware the server built (FirmwareBuild) sent over the air to its controller (docs/PROTOCOL.md 12). Version is the
/// build's, From what the controller ran when the person sent it. It waits for the controller's session, goes in a
/// transfer signed by the server's firmware key, and is Written once the controller has it whole; the controller restarts
/// into it on trial, and its next session says what came of it: Running, or WentBack. Words say what happened, for the
/// person. The record stays while its account does, as the builds do: which firmware went to which controller.
/// </summary>
public sealed class FirmwareUpdate
{
    /// <summary>One that waits longer than this for its controller does not go: the person sends it again.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);

    public const int MaxWords = 300;

    public Guid Id { get; }
    public Guid OwnerId { get; }
    public Guid ThingId { get; }
    public Guid BuildId { get; }
    public string Version { get; }
    public string From { get; }
    public UpdateState State { get; private set; }

    /// <summary>The firmware's bytes (the app, owlos.bin).</summary>
    public long Size { get; }

    /// <summary>How many of them the controller has, while it is sent.</summary>
    public long Sent { get; private set; }

    /// <summary>What happened, in a line for the person: why it was refused, failed, went back.</summary>
    public string Words { get; private set; }

    public DateTimeOffset Created { get; }
    public DateTimeOffset? Started { get; private set; }
    public DateTimeOffset? Finished { get; private set; }

    public FirmwareUpdate(Guid id, Guid ownerId, Guid thingId, Guid buildId, string version, string from, UpdateState state, long size,
                          long sent, string words, DateTimeOffset created, DateTimeOffset? started, DateTimeOffset? finished)
    {
        Id = id;
        OwnerId = ownerId;
        ThingId = thingId;
        BuildId = buildId;
        Version = version;
        From = from;
        State = state;
        Size = size;
        Sent = sent;
        Words = words;
        Created = created;
        Started = started;
        Finished = finished;
    }

    /// <summary>A build to go to its controller, which runs from now: it waits for the controller's session.</summary>
    public static FirmwareUpdate Ask(Guid id, Guid ownerId, Guid thingId, Guid buildId, string version, string from, long size, DateTimeOffset now) =>
        new(id, ownerId, thingId, buildId, version, from, UpdateState.Waiting, size, 0, "", now, null, null);

    /// <summary>Running, went back, refused or failed: nothing more happens to it.</summary>
    public bool Over => State is UpdateState.Running or UpdateState.WentBack or UpdateState.Refused or UpdateState.Failed;

    /// <summary>It goes now, from its first byte (again, when a try before did not get through).</summary>
    public void Begin(DateTimeOffset now)
    {
        State = UpdateState.Sending;
        Sent = 0;
        Words = "";
        Started ??= now;
    }

    public void Progress(long sent) => Sent = Math.Clamp(sent, 0, Size);

    /// <summary>The link ended while it was sent: it waits for the controller's next session, and goes from the start.</summary>
    public void Wait(string words)
    {
        State = UpdateState.Waiting;
        Sent = 0;
        Words = Cut(words);
    }

    public void Wrote()
    {
        State = UpdateState.Written;
        Sent = Size;
        Words = "";
    }

    public void Ran(string words, DateTimeOffset now) => End(UpdateState.Running, words, now);

    public void WentBackTo(string words, DateTimeOffset now) => End(UpdateState.WentBack, words, now);

    public void Refuse(string words, DateTimeOffset now) => End(UpdateState.Refused, words, now);

    public void Fail(string words, DateTimeOffset now) => End(UpdateState.Failed, words, now);

    private void End(UpdateState state, string words, DateTimeOffset now)
    {
        State = state;
        Words = Cut(words);
        Finished = now;
    }

    private static string Cut(string words) => words.Length > MaxWords ? words[..MaxWords] : words;
}
