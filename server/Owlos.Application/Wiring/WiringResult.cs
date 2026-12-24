using Owlos.Domain;

namespace Owlos.Application;

/// <summary>A checked wiring: the devices with every option filled in, or the problems; the notes either way.</summary>
public sealed record WiringResult(IReadOnlyList<WiringDevice> Devices, IReadOnlyList<WiringProblem> Problems, IReadOnlyList<WiringNote> Notes)
{
    public bool Ok => Problems.Count == 0;
}
