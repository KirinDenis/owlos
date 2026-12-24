namespace Owlos.Application;

/// <summary>An option of a driver: a whole number between Min and Max, or one of Values; Default when the wiring does not say it.</summary>
public sealed class CatalogOption
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required int Default { get; init; }
    public int? Min { get; init; }
    public int? Max { get; init; }
    public IReadOnlyList<CatalogChoice>? Values { get; init; }

    public bool Allows(int value)
    {
        if (Values is not null)
        {
            return Values.Any(v => v.Value == value);
        }

        return (Min is null || value >= Min) && (Max is null || value <= Max);
    }
}
