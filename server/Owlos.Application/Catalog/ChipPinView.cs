namespace Owlos.Application;

/// <summary>
/// One pin of a chip as the wiring form shows it: its number and name, what it
/// can do, and - when it is not free to use - why (Reserved), or what to mind
/// (Note: all its catches, one sentence each).
/// </summary>
public sealed record ChipPinView(int Gpio, string Name, bool InputOnly, bool Analog, bool AnalogOnly, bool Pwm, string? Reserved, string? Note);
