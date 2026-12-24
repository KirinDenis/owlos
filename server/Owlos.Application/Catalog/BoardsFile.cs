namespace Owlos.Application;

/// <summary>catalog/boards.json as it is written.</summary>
public sealed class BoardsFile
{
    public string About { get; init; } = "";
    public required IReadOnlyList<CatalogBoard> Boards { get; init; }
}
