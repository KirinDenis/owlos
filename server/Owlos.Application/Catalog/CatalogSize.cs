namespace Owlos.Application;

/// <summary>A display's own size, when it has only one; Round: a round panel, Mono: one colour.</summary>
public sealed class CatalogSize
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public bool Round { get; init; }
    public bool Mono { get; init; }
}
