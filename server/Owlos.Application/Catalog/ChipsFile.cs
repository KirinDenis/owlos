namespace Owlos.Application;

/// <summary>catalog/chips.json as it is written.</summary>
public sealed class ChipsFile
{
    public string About { get; init; } = "";
    public required IReadOnlyList<CatalogChip> Chips { get; init; }
}
