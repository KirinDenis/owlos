namespace Owlos.Application;

/// <summary>
/// One step of a property's readings as the store counts them (IReadings.Steps):
/// the property, which step (from 0, the oldest), and the average, the lowest,
/// the highest and the number of its readings.
/// </summary>
public sealed record ReadingStep(string Driver, string Name, int Step, double Avg, double Min, double Max, int Count);
