namespace Owlos.Application;

/// <summary>One allowed value of an option, with its label; a partner board's choice names its chip too.</summary>
public sealed class CatalogChoice
{
    public required int Value { get; init; }
    public required string Title { get; init; }
    public string? Chip { get; init; }
}
