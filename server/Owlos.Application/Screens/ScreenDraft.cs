namespace Owlos.Application;

/// <summary>
/// A display's screen with a draft of its dashboard, for the panel's screen editor (docs/ARCHITECTURE.md
/// 11.4; DraftScreen): what its twin draws it from, as for the screen itself (ScreenTwin) - the wiring, the
/// screen as a firmware would hold it with the draft (its layout, then its settings), the other controllers'
/// values and the histories it would be sent, the controller's own values as the server last heard them -
/// with Layout, the key of the draft's layout (8 hex digits), and Held, the key of the layout the
/// controller's firmware holds for this display ("" when it holds none), or null when its controller has not
/// said since the server started. Layout and Held the same: a build would change nothing of the screen's
/// layout, and the draft goes to the controller as settings once it is saved. Gone: the first tile whose value
/// is gone, said as a save would refuse it (DashboardCheck), drawn as the display draws it; null when none is.
/// </summary>
public sealed record ScreenDraft(byte[] Wiring, byte[] Screen, byte[] Values, byte[] Histories, IReadOnlyList<PropertyView> Properties,
                                 bool Online, DateTimeOffset Now, string Layout, string? Held, string? Gone);
