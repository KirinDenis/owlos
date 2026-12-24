namespace Owlos.Application;

/// <summary>
/// Who draws a display, as its controller's session says it: Itself - the
/// controller, from the layout its firmware was built with, and the server
/// sends it only settings (docs/PROTOCOL.md 8); Built - its firmware holds a
/// layout for this display at all, and Key is that layout's key (its HELLO's;
/// 0 when it holds none). Built but not Itself: the screen was laid out again
/// since that build, and the server draws it until it is built again.
/// </summary>
public sealed record ScreenDrawing(bool Itself, bool Built, uint Key = 0);
