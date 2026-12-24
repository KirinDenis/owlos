namespace Owlos.Application;

/// <summary>Why a wiring cannot go out: the device (its id, or its number when it has none), the field ("pins.sda", "options.model", "") and what to do.</summary>
public sealed record WiringProblem(string Device, string Field, string Message);
