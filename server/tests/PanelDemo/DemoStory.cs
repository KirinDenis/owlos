namespace Owlos.PanelDemo;

/// <summary>How a demo controller's made-up week went (DemoHistory).</summary>
public enum DemoStory
{
    /// <summary>Online all week.</summary>
    Steady,

    /// <summary>The power went for an hour two days ago; it came back by itself.</summary>
    PowerCut,

    /// <summary>A weak signal: it drops for some minutes about once a day, and a brownout once.</summary>
    Drops,

    /// <summary>Its firmware crashed three days ago and it restarted.</summary>
    Panic,

    /// <summary>It is on a light's circuit: off every night, on again every morning.</summary>
    Nights,

    /// <summary>Added in the panel, never connected yet.</summary>
    Never,
}
