namespace Owlos.Application;

/// <summary>The names of a LiveKind.Screen event (Driver: the display's device).</summary>
public static class LiveScreen
{
    /// <summary>A person chose what it shows (Value: the dashboard's id, empty for the clock): it is drawn again.</summary>
    public const string Set = "set";

    /// <summary>A new picture was drawn for it (Value: its CRC32 in hex): the panel's preview changes.</summary>
    public const string Drawn = "drawn";

    /// <summary>Its controller shows that picture now (Value: its CRC32 in hex).</summary>
    public const string Shown = "shown";

    /// <summary>Its controller would not take the picture (Value: ScreenFrames.TooBig or Unusable): it waits for the next one.</summary>
    public const string Refused = "refused";
}
