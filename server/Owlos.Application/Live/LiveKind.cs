namespace Owlos.Application;

/// <summary>The kinds of LiveEvent.</summary>
public static class LiveKind
{
    /// <summary>A value is new (Driver, Name, Value).</summary>
    public const string Value = "value";

    /// <summary>The controller is online (Value: how - "udp", "http").</summary>
    public const string Online = "online";

    /// <summary>The controller is offline (Value: why - a LinkEnd word).</summary>
    public const string Offline = "offline";

    /// <summary>A person set a value (Driver, Name, Value): the gateway sends it to the controller now.</summary>
    public const string Wish = "wish";

    /// <summary>The wiring changed: the gateway sends it to the controller now.</summary>
    public const string Wiring = "wiring";

    /// <summary>The controller runs its new wiring now (Value: its CRC).</summary>
    public const string WiringTaken = "wiring_taken";

    /// <summary>The controller has a new secret: its session ends now.</summary>
    public const string Key = "key";

    /// <summary>The controller was deleted.</summary>
    public const string Removed = "removed";

    /// <summary>The controller's owner was blocked: its session ends now, and its HELLO is refused (ERROR 3) until the owner is unblocked.</summary>
    public const string Refused = "refused";

    /// <summary>A display (Driver: its device): what it shows was chosen, a picture was drawn, its controller shows it (Name, LiveScreen).</summary>
    public const string Screen = "screen";

    /// <summary>A person saved a dashboard (Name "saved") or deleted it (Name "removed"); Value: its id. ThingId is empty. Its pages open elsewhere and the screens that show it are drawn again.</summary>
    public const string Dashboard = "dashboard";

    /// <summary>A firmware build of the controller is queued, running, done or failed (Name: the build's id, Value: its state).</summary>
    public const string Build = "build";

    /// <summary>
    /// A firmware sent over the air to the controller (docs/PROTOCOL.md 12) is waiting, sending, written, running, went_back,
    /// refused or failed (Name: the update's id, Value: its state, Driver: how many of its bytes the controller has).
    /// </summary>
    public const string Update = "update";
}
