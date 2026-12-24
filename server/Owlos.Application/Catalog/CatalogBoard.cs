namespace Owlos.Application;

/// <summary>
/// A board of catalog/boards.json: a board made with its devices on pins of
/// its own (the OWLOS Air Quality). Picked in the panel, a controller's wiring
/// is filled in with its devices; the server checks each at its start as it
/// checks a wiring (WiringCheck), so a board here always fits its chip.
/// </summary>
public sealed class CatalogBoard
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Chip { get; init; }
    /// <summary>What is on it, for a person: shown where the board is picked.</summary>
    public string About { get; init; } = "";
    /// <summary>Its wiring, as the panel would send it.</summary>
    public required IReadOnlyList<DeviceRequest> Devices { get; init; }
}
