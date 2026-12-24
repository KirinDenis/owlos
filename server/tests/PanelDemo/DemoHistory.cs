using Microsoft.EntityFrameworkCore;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Infrastructure.Data;

namespace Owlos.PanelDemo;

/// <summary>
/// The made-up past of the demo house, written straight into its own database:
/// a week of connections for each controller (its DemoStory) and a day of
/// numbers every five minutes while it was online - so the panel has a strip
/// and graphs to show from the first minute. Everything after the start is
/// real: the fake boards report it over UDP.
/// </summary>
public static class DemoHistory
{
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    /// <summary>The soil probe stopped answering this long before the start: its graph ends there.</summary>
    private static readonly TimeSpan SilentFor = TimeSpan.FromHours(5);

    public static async Task<int> Write(OwlosDb db, Catalog catalog, IReadOnlyList<DemoThing> things, DateTimeOffset start)
    {
        int readings = 0;
        foreach (DemoThing t in things)
        {
            List<DemoSpan> spans = Spans(t.C.Story, start);
            Guid? via = t.C.Via is null ? null : things.First(x => x.C.Key == t.C.Via).Id;
            long boot = 1;
            foreach (DemoSpan s in spans)
            {
                long packets = (long)((s.Ended - s.Began).TotalSeconds / 10);
                long retries = t.C.Rssi < -80 ? packets / 40 : packets / 400;
                db.Links.Add(new ThingLink(0, t.Id, s.Began, s.Ended, s.Ended, s.EndReason, boot, s.Restarted, s.Reset, "0.1.0", via, "home",
                                           "02:AA:BB:CC:DD:EE", 6, $"192.168.1.{t.C.Last}", DemoValues.SignalAt(t.C, s.Began), packets, retries));
                if (s.Restarted || s.EndReason == LinkEnd.Restarted)
                {
                    boot++;
                }
            }

            for (DateTimeOffset at = start.AddDays(-1); at < start; at += Step)
            {
                if (!spans.Any(s => s.Began <= at && at <= s.Ended))
                {
                    continue;
                }

                db.Readings.Add(new Reading(0, t.Id, WiringDevice.SystemId, "rssi", at, DemoValues.SignalAt(t.C, at)));
                readings++;
                foreach (DeviceRequest d in t.C.Devices)
                {
                    bool silentNow = t.C.Key + "." + d.Id == DemoHouse.Silent && at > start - SilentFor;
                    CatalogDriver? driver = catalog.Driver(d.Driver);
                    if (driver is null || silentNow)
                    {
                        continue;
                    }

                    foreach (CatalogValue v in driver.Values)
                    {
                        double? value = v.Access == "read" ? DemoValues.At(t.C, d.Id!, v.Name, at) : DemoValues.WishAt(t.C, d.Id!, v.Name, at);
                        if (value is not null && v.Type != "text")
                        {
                            db.Readings.Add(new Reading(0, t.Id, d.Id!, v.Name, at, value.Value));
                            readings++;
                        }
                    }
                }
            }
        }

        await db.SaveChangesAsync();

        // Added a week ago, as the week of connections says.
        List<Guid> ids = things.Select(t => t.Id).ToList();
        DateTimeOffset added = start.AddDays(-8);
        await db.Things.Where(x => ids.Contains(x.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.Created, added));
        return readings;
    }

    private static List<DemoSpan> Spans(DemoStory story, DateTimeOffset start)
    {
        DateTimeOffset weekAgo = start.AddDays(-7).AddHours(-3);
        // The last made-up link ends as the demo's server starts: "the server stopped".
        DateTimeOffset last = start.AddMinutes(-1);
        switch (story)
        {
            case DemoStory.Steady:
                return new List<DemoSpan> { new(weekAgo, last, LinkEnd.ServerStopped, false, "") };
            case DemoStory.PowerCut:
            {
                DateTimeOffset cut = start.AddDays(-2).AddHours(-5);
                return new List<DemoSpan>
                {
                    new(weekAgo, cut, LinkEnd.Silent, false, ""),
                    new(cut.AddMinutes(48), last, LinkEnd.ServerStopped, true, ResetReason.PowerOn),
                };
            }

            case DemoStory.Panic:
            {
                DateTimeOffset crash = start.AddDays(-3).AddHours(-2);
                return new List<DemoSpan>
                {
                    new(weekAgo, crash, LinkEnd.Restarted, false, ""),
                    new(crash.AddSeconds(9), last, LinkEnd.ServerStopped, true, ResetReason.Panic),
                };
            }

            case DemoStory.Drops:
                return Drops(weekAgo, last);
            case DemoStory.Nights:
                return Nights(weekAgo, last);
            default:
                return new List<DemoSpan>();
        }
    }

    /// <summary>A weak signal: online for some hours, gone for some minutes, again and again; the fourth time a brownout restarts it.</summary>
    private static List<DemoSpan> Drops(DateTimeOffset from, DateTimeOffset last)
    {
        int[] hours = { 26, 9, 31, 14, 22, 19, 27, 11 };
        int[] gapMinutes = { 12, 35, 7, 22, 40, 9, 18, 26 };
        List<DemoSpan> spans = new List<DemoSpan>();
        DateTimeOffset at = from;
        bool restarted = false;
        string reset = "";
        int i = 0;
        while (true)
        {
            DateTimeOffset end = at.AddHours(hours[i % hours.Length]);
            if (end >= last)
            {
                spans.Add(new DemoSpan(at, last, LinkEnd.ServerStopped, restarted, reset));
                return spans;
            }

            bool brownout = i == 3;
            spans.Add(new DemoSpan(at, end, brownout ? LinkEnd.Restarted : LinkEnd.Silent, restarted, reset));
            restarted = brownout;
            reset = brownout ? ResetReason.Brownout : "";
            at = brownout ? end.AddSeconds(12) : end.AddMinutes(gapMinutes[i % gapMinutes.Length]);
            i++;
        }
    }

    /// <summary>On a light's circuit: on from 07:05 to 23:00 every day (the house's own time), a restart from power each morning.</summary>
    private static List<DemoSpan> Nights(DateTimeOffset from, DateTimeOffset last)
    {
        List<DemoSpan> spans = new List<DemoSpan>();
        DateTime day = TimeZoneInfo.ConvertTime(from, TimeZoneInfo.Local).Date;
        bool first = true;
        while (true)
        {
            DateTimeOffset on = Local(day.AddHours(7).AddMinutes(5));
            DateTimeOffset off = Local(day.AddHours(23));
            day = day.AddDays(1);
            if (on >= last)
            {
                return spans;
            }

            if (off <= from)
            {
                continue;
            }

            DateTimeOffset began = on < from ? from : on;
            string reset = first ? "" : ResetReason.PowerOn;
            if (off >= last)
            {
                spans.Add(new DemoSpan(began, last, LinkEnd.ServerStopped, !first, reset));
                return spans;
            }

            spans.Add(new DemoSpan(began, off, LinkEnd.Silent, !first, reset));
            first = false;
        }
    }

    /// <summary>A moment of the house's own clock (this computer's time zone) as UTC.</summary>
    private static DateTimeOffset Local(DateTime local) => new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToUniversalTime();
}
