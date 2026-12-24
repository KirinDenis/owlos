namespace Owlos.Application;

/// <summary>
/// A screen its controller draws itself, as the panel's twin draws it (docs/ARCHITECTURE.md 11.3): the
/// bytes the controller has - the wiring it is sent (docs/PROTOCOL.md 6), the screen as its firmware holds
/// it, its layout then its settings (8.1), and what the server sends it for the screen, the other
/// controllers' values (8.2) and the histories (8.3), empty when there are none yet - with the
/// controller's own values as the server last heard them, whether it is online, and the server's time now.
/// The browser draws the screen from them with the controller's own C (firmware/twin).
/// </summary>
public sealed record ScreenTwin(byte[] Wiring, byte[] Screen, byte[] Values, byte[] Histories, IReadOnlyList<PropertyView> Properties,
                                bool Online, DateTimeOffset Now);
