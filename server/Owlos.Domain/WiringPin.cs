namespace Owlos.Domain;

/// <summary>A pin of a device: its role in the driver ("data", "sda", "cs") and the GPIO it is on.</summary>
public sealed record WiringPin(string Role, int Gpio);
