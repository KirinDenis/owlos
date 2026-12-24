namespace Owlos.Protocol;

/// <summary>In a HELLO: a display the controller draws itself (its device's id in the wiring), and the key of the layout its firmware was built with.</summary>
public sealed record BuiltScreen(string Device, uint Key);
