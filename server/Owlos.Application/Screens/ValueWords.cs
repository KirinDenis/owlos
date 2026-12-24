using System.Globalization;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// Values in words as the panel writes them (web/js/format.js and tiles.js),
/// for the screens the server draws: a number to the decimals its unit suits,
/// the unit's sign, a bool's two words. English (en-GB), whatever the server's
/// culture: the same words on the display as in the browser.
/// </summary>
public static class ValueWords
{
    private static readonly Dictionary<string, string> Units = new()
    {
        ["C"] = "°C",
        ["deg"] = "°",
        ["%"] = "%",
        ["hPa"] = "hPa",
        ["lx"] = "lx",
        ["V"] = "V",
        ["dBm"] = "dBm",
        ["ms"] = "ms",
        ["B"] = "B",
        ["s"] = "s",
        ["ppm"] = "ppm",
        ["ppb"] = "ppb",
    };

    private static readonly Dictionary<string, string[]> Bools = new()
    {
        ["motion"] = new[] { "Motion", "No motion" },
        ["pressed"] = new[] { "Pressed", "Released" },
        ["online"] = new[] { "Online", "Offline" },
        ["on"] = new[] { "On", "Off" },
    };

    private static readonly string[] YesNo = { "Yes", "No" };

    /// <summary>A unit as it is written next to a number: "C" is "°C".</summary>
    public static string Unit(string unit) => Units.TryGetValue(unit, out string? sign) ? sign : unit;

    /// <summary>The decimals that suit a unit: a temperature to a tenth, a humidity whole.</summary>
    public static int Decimals(string unit, double value)
    {
        switch (unit)
        {
            case "C":
                return 1;
            case "%":
            case "hPa":
            case "lx":
            case "dBm":
            case "deg":
            case "ms":
            case "ppm":
            case "ppb":
                return 0;
            case "V":
                return 2;
            default:
                return value == Math.Floor(value) ? 0 : 2;
        }
    }

    /// <summary>A number for its unit ("21.5", "1,013"); a text that is not a number, as it is.</summary>
    public static string Number(string value, string unit)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v))
        {
            return value;
        }

        return Number(v, unit);
    }

    public static string Number(double value, string unit) => Fixed(value, Decimals(unit, value));

    /// <summary>A number to so many decimals, with the thousands marked: "1,013.25".</summary>
    public static string Fixed(double value, int decimals)
    {
        string format = decimals <= 0 ? "#,0" : "#,0." + new string('0', decimals);
        return value.ToString(format, CultureInfo.InvariantCulture);
    }

    /// <summary>The words of a bool, true first: "Motion", "No motion".</summary>
    public static IReadOnlyList<string> BoolWords(string name) => Bools.TryGetValue(name, out string[]? words) ? words : YesNo;

    /// <summary>A bool's text as the controller says it ("true", "false").</summary>
    public static bool IsTrue(string value) => value == "true";

    /// <summary>A value as the person reads it: "21.5 °C", "On", the text itself.</summary>
    public static string Shown(PropertyType type, string name, string unit, string value)
    {
        if (type == PropertyType.Bool)
        {
            return BoolWords(name)[IsTrue(value) ? 0 : 1];
        }

        if (type == PropertyType.Text)
        {
            return value;
        }

        return $"{Number(value, unit)} {Unit(unit)}".Trim();
    }

    /// <summary>How long ago, as the panel says it: "now", "20 s ago", "5 min ago", "3 h ago", "yesterday", "4 days ago".</summary>
    public static string Ago(DateTimeOffset at, DateTimeOffset now)
    {
        long s = Math.Max(0, (long)Math.Round((now - at).TotalSeconds));
        if (s < 10)
        {
            return "now";
        }

        if (s < 60)
        {
            return $"{s / 10 * 10} s ago";
        }

        long m = s / 60;
        if (m < 60)
        {
            return $"{m} min ago";
        }

        long h = m / 60;
        if (h < 24)
        {
            return $"{h} h ago";
        }

        long d = h / 24;
        return d == 1 ? "yesterday" : $"{d} days ago";
    }
}
