namespace Owlos.Application;

/// <summary>PUT /api/things/{id}/wiring: the whole wiring, and the chip while the controller has not said it.</summary>
public sealed record WiringRequest(string? Chip, IReadOnlyList<DeviceRequest>? Devices);
