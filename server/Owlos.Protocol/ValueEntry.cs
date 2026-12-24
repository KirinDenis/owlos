namespace Owlos.Protocol;

/// <summary>One value of a REPORT or a SET: its number from the declaration, and the value.</summary>
public sealed record ValueEntry(byte Number, WireValue Value);
