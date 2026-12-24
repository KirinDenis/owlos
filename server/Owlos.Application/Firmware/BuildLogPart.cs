namespace Owlos.Application;

/// <summary>A piece of a build's log: whole lines from a byte on, and the byte the next piece starts at.</summary>
public sealed record BuildLogPart(string Text, long Next);
