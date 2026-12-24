using Owlos.Domain;

namespace Owlos.Application;

/// <summary>A controller's session is over (it went silent, said goodbye, got a new key...): its link ends, its panel hears it is offline.</summary>
public sealed class BoardGone
{
    private readonly Accounts _accounts;
    private readonly ILinks _links;

    public BoardGone(Accounts accounts, ILinks links)
    {
        _accounts = accounts;
        _links = links;
    }

    /// <summary>Ends the link; "offline" is told only when it was this call that ended it (not a new HELLO first).</summary>
    public async Task Handle(Thing t, ThingLink link, string reason)
    {
        link.End(_accounts.Now, reason);
        if (!await _links.Update(link))
        {
            return;
        }

        // Offline from the link's end, not a minute later when LastSeen grows old.
        t.Left(link.Ended!.Value);
        await _accounts.Things.SaveLeft(t.Id, link.Ended.Value);
        _accounts.Live.Publish(new LiveEvent(LiveKind.Offline, t.OwnerId, t.Id, "", "", reason, _accounts.Now));
    }
}
