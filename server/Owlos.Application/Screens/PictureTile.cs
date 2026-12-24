namespace Owlos.Application;

/// <summary>
/// One tile of a screen, ready to draw: its kind (Domain's TileKind), where it
/// is on the grid (column X, row Y, W columns and H rows), its label, and what
/// its kind shows - the words are made already (ValueWords), so the painter
/// only lays them out.
/// </summary>
public sealed record PictureTile(string Kind, int X, int Y, int W, int H, string Label)
{
    /// <summary>The value big: a number ("22.2"), or words ("No motion", "On", a text); empty: none.</summary>
    public string Value { get; init; } = "";

    /// <summary>The value's unit as it is written ("°C"), after the number; empty for words.</summary>
    public string Unit { get; init; } = "";

    /// <summary>The value's unit as the controller says it ("C"): the graph's marks are numbers of it.</summary>
    public string UnitCode { get; init; } = "";

    /// <summary>A line under the value: "Day 20.1 to 22.5 °C", "On 23 % of the day".</summary>
    public string Foot { get; init; } = "";

    /// <summary>Beside the label, on the right: the age of a stale value ("2 h ago").</summary>
    public string Note { get; init; } = "";

    public TileLook Look { get; init; } = TileLook.Live;

    /// <summary>A switch's state; null: not a bool.</summary>
    public bool? On { get; init; }

    /// <summary>A gauge's number and its ends.</summary>
    public double? Number { get; init; }

    public double Min { get; init; }
    public double Max { get; init; }

    /// <summary>The history from From to To, oldest first (a bool's points are the shares of their steps it was true).</summary>
    public IReadOnlyList<SeriesPoint> Series { get; init; } = Array.Empty<SeriesPoint>();

    public DateTimeOffset From { get; init; }
    public DateTimeOffset To { get; init; }

    /// <summary>The value is a bool: its history is drawn as columns of the share it was true.</summary>
    public bool Bool { get; init; }

    /// <summary>A graph's span in words, beside its label: "1 day".</summary>
    public string Span { get; init; } = "";
}
