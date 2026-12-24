using Owlos.Protocol;

namespace Owlos.FakeBoard;

/// <summary>One value a board declares, and what it holds now.</summary>
public sealed record BoardValue(DeclaredValue Declared, WireValue Value);
