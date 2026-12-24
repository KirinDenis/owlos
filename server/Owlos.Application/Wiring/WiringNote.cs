namespace Owlos.Application;

/// <summary>A pin with a catch, allowed: said next to it in the panel ("a strapping pin: ...").</summary>
public sealed record WiringNote(string Device, string Role, int Gpio, string Note);
