using System.Globalization;

namespace Owlos.Application;

/// <summary>GPIO numbers written as the catalog writes them: "0-19, 21-23, 25" - single numbers and ranges, by commas.</summary>
public static class PinSet
{
    public const int MaxGpio = 255;

    /// <summary>The numbers of the text; an empty set for null or ""; FormatException for anything else that is not such a list.</summary>
    public static HashSet<int> Parse(string? text)
    {
        HashSet<int> pins = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return pins;
        }

        foreach (string part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int dash = part.IndexOf('-');
            if (dash < 0)
            {
                pins.Add(Number(part, text));
                continue;
            }

            int from = Number(part[..dash], text);
            int to = Number(part[(dash + 1)..], text);
            if (to < from)
            {
                throw new FormatException($"'{text}': the range {part} goes down.");
            }

            for (int n = from; n <= to; n++)
            {
                pins.Add(n);
            }
        }

        return pins;
    }

    private static int Number(string s, string text)
    {
        if (!int.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n > MaxGpio)
        {
            throw new FormatException($"'{text}' is not a list of GPIO numbers 0 to {MaxGpio}.");
        }

        return n;
    }
}
