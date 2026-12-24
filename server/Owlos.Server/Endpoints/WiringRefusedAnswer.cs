using Owlos.Application;

namespace Owlos.Server.Endpoints;

/// <summary>A wiring that was not kept (400 bad_wiring): the short message and every problem, each where it is in the form.</summary>
public sealed record WiringRefusedAnswer(string Error, string Message, IReadOnlyList<WiringProblem> Problems);
