namespace Owlos.Application;

/// <summary>What a wiring sent came to: kept (Wiring) or not, because of the Problems - each where it is, for the form.</summary>
public sealed record WiringOutcome(WiringView? Wiring, IReadOnlyList<WiringProblem> Problems);
