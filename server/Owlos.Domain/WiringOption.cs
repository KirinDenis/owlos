namespace Owlos.Domain;

/// <summary>An option of a device ("model" 22, "every" 10): every option is a whole number, as the wiring's bytes carry it.</summary>
public sealed record WiringOption(string Key, int Value);
