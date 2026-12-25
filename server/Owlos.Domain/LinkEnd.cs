namespace Owlos.Domain;

/// <summary>Why a link ended (ThingLink.EndReason): the words the panel counts and explains.</summary>
public static class LinkEnd
{
    /// <summary>No packet for Boards:SilentSeconds: the power, the WiFi or the way to the server went.</summary>
    public const string Silent = "silent";

    /// <summary>The controller said goodbye (BYE): it was going to sleep, or restarting on purpose.</summary>
    public const string Bye = "bye";

    /// <summary>A HELLO of a later boot came: the controller restarted (the next link's Reset says why).</summary>
    public const string Restarted = "restarted";

    /// <summary>A HELLO of the same boot came: it lost the server for a while (its WiFi, an unanswered PING) and came back.</summary>
    public const string Rejoined = "rejoined";

    /// <summary>The server stopped, or found the link still open when it started again.</summary>
    public const string ServerStopped = "server_stopped";

    /// <summary>The person gave the controller a new secret: the old one's session ends at once.</summary>
    public const string KeyChanged = "key_changed";

    /// <summary>The server ended it: the controller broke the protocol (a transfer it never took, too many packets), or its owner was blocked.</summary>
    public const string Dropped = "dropped";

    public static readonly IReadOnlyList<string> All = new[] { Silent, Bye, Restarted, Rejoined, ServerStopped, KeyChanged, Dropped };
}
