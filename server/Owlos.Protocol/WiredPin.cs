namespace Owlos.Protocol;

/// <summary>One pin of a wired device: its role for the driver ("data", "sda", "cs") and the GPIO.</summary>
public sealed record WiredPin(string Role, byte Gpio);
