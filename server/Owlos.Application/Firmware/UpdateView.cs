using Owlos.Domain;

namespace Owlos.Application;

/// <summary>A firmware sent over the air as the panel shows it (FirmwareUpdate): Sent, how many of its Size bytes the controller has.</summary>
public sealed record UpdateView(Guid Id, Guid Build, Guid Thing, string Version, string From, UpdateState State, long Size, long Sent,
                                string Words, DateTimeOffset Created, DateTimeOffset? Started, DateTimeOffset? Finished)
{
    public static UpdateView Of(FirmwareUpdate u) =>
        new(u.Id, u.BuildId, u.ThingId, u.Version, u.From, u.State, u.Size, u.Sent, u.Words, u.Created, u.Started, u.Finished);

    /// <summary>The state as the API spells it: waiting, sending, written, running, went_back, refused, failed.</summary>
    public static string StateWord(UpdateState s) => s switch
    {
        UpdateState.Sending => "sending",
        UpdateState.Written => "written",
        UpdateState.Running => "running",
        UpdateState.WentBack => "went_back",
        UpdateState.Refused => "refused",
        UpdateState.Failed => "failed",
        _ => "waiting",
    };
}
