namespace Owlos.Application;

/// <summary>How a tile on a screen looks, as its value stands (one colour, one meaning, as in the panel).</summary>
public enum TileLook
{
    /// <summary>The value as its controller says it now.</summary>
    Live,

    /// <summary>Its controller is offline: the last value, dimmed, with its age.</summary>
    Stale,

    /// <summary>A wish its controller has not carried out yet.</summary>
    Waiting,

    /// <summary>Its controller has no such value now, or is gone.</summary>
    Missing,
}
