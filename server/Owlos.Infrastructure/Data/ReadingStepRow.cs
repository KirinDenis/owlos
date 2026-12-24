namespace Owlos.Infrastructure.Data;

/// <summary>A row of EfReadings.Steps' query: the columns are named as these properties.</summary>
public sealed class ReadingStepRow
{
    public string Driver { get; set; } = "";
    public string Name { get; set; } = "";
    public int Step { get; set; }
    public double Avg { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }
    public int Count { get; set; }
}
