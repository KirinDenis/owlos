using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>GET /api/things/{id}/links?days=7: when and how my controller was online, its drops and its restarts.</summary>
public sealed class GetConnection
{
    public const int MaxDays = 90;
    public const int MaxLinks = 2000;

    private readonly Accounts _accounts;
    private readonly ILinks _links;
    private readonly ThingsOptions _options;

    public GetConnection(Accounts accounts, ILinks links, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _links = links;
        _options = options.Value;
    }

    public async Task<Result<ConnectionView>> Handle(Authed me, Guid id, int days)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        if (days < 1 || days > MaxDays)
        {
            return Fails.BadRequest($"days: 1 to {MaxDays}.");
        }

        DateTimeOffset now = _accounts.Now;
        DateTimeOffset from = now.AddDays(-days);
        IReadOnlyList<ThingLink> links = await _links.Since(t.Id, from, MaxLinks);
        return Result<ConnectionView>.Success(Summary(t, links, days, from, now, _options.Online));
    }

    /// <summary>The record of these links over [from, now]: an open link counts as online up to now only while the controller is.</summary>
    public static ConnectionView Summary(Thing t, IReadOnlyList<ThingLink> links, int days, DateTimeOffset from, DateTimeOffset now, TimeSpan online)
    {
        bool isOnline = t.IsOnline(now, online);
        double onlineSeconds = 0;
        int drops = 0;
        int restarts = 0;
        int faults = 0;
        Dictionary<string, int> by = new Dictionary<string, int>();
        foreach (ThingLink l in links)
        {
            DateTimeOffset end = l.Ended ?? (isOnline ? now : l.LastHeard);
            DateTimeOffset a = l.Began > from ? l.Began : from;
            if (end > a)
            {
                onlineSeconds += (end - a).TotalSeconds;
            }

            if (l.Ended is { } ended && ended >= from && l.EndReason is LinkEnd.Silent or LinkEnd.Rejoined)
            {
                drops++;
            }

            if (l.Restarted && l.Began >= from)
            {
                restarts++;
                string reason = l.Reset.Length > 0 ? l.Reset : ResetReason.Unknown;
                by[reason] = by.GetValueOrDefault(reason) + 1;
                if (ResetReason.IsFault(reason))
                {
                    faults++;
                }
            }
        }

        double share = Math.Clamp(onlineSeconds / (now - from).TotalSeconds, 0, 1);
        List<LinkView> views = links.Select(Of).ToList();
        return new ConnectionView(days, isOnline, t.LastSeen, share, drops, restarts, faults, by, views);
    }

    public static LinkView Of(ThingLink l) =>
        new(l.Began, l.LastHeard, l.Ended, l.EndReason, l.Restarted, l.Reset, l.Restarted && ResetReason.IsFault(l.Reset), l.Firmware, l.GatewayId, l.Ssid,
            l.Bssid, l.Channel, l.Ip, l.Rssi, l.Packets, l.Retries);
}
