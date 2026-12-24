using System.Globalization;

namespace Owlos.Render;

/// <summary>
/// The marks along a graph's axes, by the panel's own rules (web/js/charts.js):
/// numbers in steps of 1, 2, 2.5 or 5 times a power of ten; times on the
/// hour, at midnight, at the display's own clock.
/// </summary>
public static class Ticks
{
    private static readonly TimeSpan[] TimeSteps =
    {
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(3), TimeSpan.FromHours(6), TimeSpan.FromHours(12),
        TimeSpan.FromDays(1), TimeSpan.FromDays(2), TimeSpan.FromDays(7), TimeSpan.FromDays(14),
    };

    /// <summary>About `about` numbers from below lo to above hi, a step a person reads at once.</summary>
    public static IReadOnlyList<double> Numbers(double lo, double hi, int about)
    {
        double raw = (hi - lo) / Math.Max(1, about);
        if (!(raw > 0) || !double.IsFinite(raw))
        {
            raw = 1;
        }

        double power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double step = 10 * power;
        foreach (double m in new[] { 1, 2, 2.5, 5, 10 })
        {
            if (m * power >= raw)
            {
                step = m * power;
                break;
            }
        }

        double first = Math.Floor(lo / step) * step;
        double last = Math.Ceiling(hi / step) * step;
        List<double> ticks = new List<double>();
        for (double v = first; v <= last + step / 2 && ticks.Count < 50; v += step)
        {
            ticks.Add(Math.Round(v / step) * step);
        }

        return ticks;
    }

    /// <summary>The decimals a step is written with: 2.5 has one, 0.25 two, 5 none.</summary>
    public static int DecimalsOf(double step)
    {
        string text = Math.Round(step, 6).ToString("0.######", CultureInfo.InvariantCulture);
        int dot = text.IndexOf('.');
        return dot < 0 ? 0 : Math.Min(3, text.Length - dot - 1);
    }

    /// <summary>
    /// About `about` times between from and to on the clock of the zone, each
    /// with its words: "14:00" over a day and a half at most, "Thu 17" over a
    /// fortnight, "17 Dec" beyond.
    /// </summary>
    public static IReadOnlyList<(DateTimeOffset At, string Words)> Times(DateTimeOffset from, DateTimeOffset to, int about, TimeZoneInfo zone)
    {
        TimeSpan span = to - from;
        TimeSpan step = TimeSpan.FromDays(30);
        foreach (TimeSpan s in TimeSteps)
        {
            if (span / s <= about + 1)
            {
                step = s;
                break;
            }
        }

        DateTime localFrom = TimeZoneInfo.ConvertTime(from, zone).DateTime;
        DateTime localTo = TimeZoneInfo.ConvertTime(to, zone).DateTime;
        DateTime t;
        if (step >= TimeSpan.FromDays(1))
        {
            t = localFrom.Date.AddDays(1);
        }
        else
        {
            // The next whole step of the day: 14:00, 14:15...
            DateTime midnight = localFrom.Date;
            long steps = (long)Math.Ceiling((localFrom - midnight) / step);
            t = midnight + step * steps;
        }

        List<(DateTimeOffset, string)> ticks = new List<(DateTimeOffset, string)>();
        while (t < localTo && ticks.Count < 50)
        {
            DateTime unspecified = DateTime.SpecifyKind(t, DateTimeKind.Unspecified);
            DateTimeOffset at = new DateTimeOffset(unspecified, zone.GetUtcOffset(unspecified));
            ticks.Add((at, Words(t, span)));
            t = step >= TimeSpan.FromDays(1) ? t.AddDays(step.TotalDays) : t + step;
        }

        return ticks;
    }

    private static string Words(DateTime local, TimeSpan span)
    {
        if (span <= TimeSpan.FromHours(36))
        {
            return local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        if (span <= TimeSpan.FromDays(14))
        {
            return local.ToString("ddd d", CultureInfo.InvariantCulture);
        }

        return local.ToString("d MMM", CultureInfo.InvariantCulture);
    }
}
