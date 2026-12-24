namespace Owlos.Application;

/// <summary>One step of a number's history, at the middle of the step: the average, the lowest and the highest of its readings, and how many.</summary>
public sealed record SeriesPoint(DateTimeOffset At, double Avg, double Min, double Max, int Count);
