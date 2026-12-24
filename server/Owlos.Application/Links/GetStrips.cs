using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// GET /api/things/strips?hours=24: for each of my controllers, the times it
/// was online in the last hours and its restarts - the list's strips, in one
/// call for all.
/// </summary>
public sealed class GetStrips
{
    public const int MaxHours = 7 * 24;
    public const int MaxLinks = 500;

    private readonly Accounts _accounts;
    private readonly ILinks _links;
    private readonly ThingsOptions _options;

    public GetStrips(Accounts accounts, ILinks links, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _links = links;
        _options = options.Value;
    }

    public async Task<Result<IReadOnlyList<StripView>>> Handle(Authed me, int hours)
    {
        if (hours < 1 || hours > MaxHours)
        {
            return Fails.BadRequest($"hours: 1 to {MaxHours}.");
        }

        DateTimeOffset now = _accounts.Now;
        DateTimeOffset from = now.AddHours(-hours);
        List<StripView> strips = new List<StripView>();
        foreach (Thing t in await _accounts.Things.ListOf(me.User.Id))
        {
            bool online = t.IsOnline(now, _options.Online);
            IReadOnlyList<ThingLink> links = await _links.Since(t.Id, from, MaxLinks);
            strips.Add(new StripView(t.Id, online, Spans(links, from, now, online)));
        }

        return Result<IReadOnlyList<StripView>>.Success(strips);
    }

    /// <summary>The links cut to the window, oldest first; a link still open ends now while the controller is online, else at its last packet.</summary>
    public static IReadOnlyList<StripSpan> Spans(IReadOnlyList<ThingLink> links, DateTimeOffset from, DateTimeOffset now, bool online)
    {
        List<StripSpan> spans = new List<StripSpan>();
        foreach (ThingLink l in links.OrderBy(l => l.Began))
        {
            DateTimeOffset end = l.Ended ?? (online ? now : l.LastHeard);
            DateTimeOffset begin = l.Began > from ? l.Began : from;
            if (end <= begin)
            {
                continue;
            }

            bool restarted = l.Restarted && l.Began >= from;
            spans.Add(new StripSpan(begin, end, restarted, restarted && ResetReason.IsFault(l.Reset)));
        }

        return spans;
    }
}
