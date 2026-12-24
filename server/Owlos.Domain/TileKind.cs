namespace Owlos.Domain;

/// <summary>What a dashboard tile shows.</summary>
public static class TileKind
{
    /// <summary>A value as a number with its unit and its age.</summary>
    public const string Value = "value";

    /// <summary>A number on a dial between Min and Max.</summary>
    public const string Gauge = "gauge";

    /// <summary>A number's history over the last Hours.</summary>
    public const string Graph = "graph";

    /// <summary>A value a person may set: on and off for a bool, a slider for a number (on a display: its state).</summary>
    public const string Switch = "switch";

    /// <summary>The title alone: a heading, a note.</summary>
    public const string Text = "text";

    /// <summary>The time and the date.</summary>
    public const string Clock = "clock";

    public static readonly IReadOnlyList<string> All = new[] { Value, Gauge, Graph, Switch, Text, Clock };

    /// <summary>The kinds that show a value, and so must name one.</summary>
    public static bool ShowsValue(string kind) => kind is Value or Gauge or Graph or Switch;
}
