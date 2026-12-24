namespace Owlos.Application;

/// <summary>A device as the panel sends it: pins and options by name ({"data": 4}); place "own" (the default) or "partner".</summary>
public sealed record DeviceRequest(string? Id, string? Driver, string? Title, string? Place, IReadOnlyDictionary<string, int>? Pins,
                                   IReadOnlyDictionary<string, int>? Options);
