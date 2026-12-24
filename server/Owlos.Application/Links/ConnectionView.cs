namespace Owlos.Application;

/// <summary>
/// A controller's record over the last Days (docs/ARCHITECTURE.md 5): the
/// share of the time it was online (0..1), its drops (it went silent or lost
/// the server), its restarts by reason and how many were faults, and its
/// links, newest first.
/// </summary>
public sealed record ConnectionView(int Days, bool Online, DateTimeOffset? LastSeen, double OnlineShare, int Drops, int Restarts, int Faults,
                                    IReadOnlyDictionary<string, int> RestartsBy, IReadOnlyList<LinkView> Links);
