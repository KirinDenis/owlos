namespace Owlos.Application;

/// <summary>One event as a person's page gets it (GET /api/live): what happened to which controller, and when.</summary>
public sealed record LiveView(string Kind, Guid Thing, string Driver, string Name, string Value, DateTimeOffset At)
{
    public static LiveView Of(LiveEvent e) => new(e.Kind, e.ThingId, e.Driver, e.Name, e.Value, e.At);
}
