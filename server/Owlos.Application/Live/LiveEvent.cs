namespace Owlos.Application;

/// <summary>
/// Something that changed, for whoever is listening now (LiveHub): the panel
/// of the controller's owner (GET /api/live), the UDP gateway, the screens.
/// Driver, Name and Value say what changed, as the kind needs them.
/// </summary>
public sealed record LiveEvent(string Kind, Guid OwnerId, Guid ThingId, string Driver, string Name, string Value, DateTimeOffset At);
