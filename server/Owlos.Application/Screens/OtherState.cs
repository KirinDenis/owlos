namespace Owlos.Application;

/// <summary>How another controller's value stands, as a screen a controller draws itself gets it (docs/PROTOCOL.md 8.2).</summary>
public static class OtherState
{
    /// <summary>Its controller is online, and the value is as it reported it last.</summary>
    public const byte Live = 0;

    /// <summary>Its controller is offline: the value is its last, as old as it is.</summary>
    public const byte Offline = 1;

    /// <summary>A person's wish waits for its controller to carry it out.</summary>
    public const byte Waiting = 2;

    /// <summary>The tile's controller is no longer the person's.</summary>
    public const byte NoController = 3;

    /// <summary>Its controller has no such value now.</summary>
    public const byte NoValue = 4;
}
