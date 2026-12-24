namespace Owlos.PanelDemo;

/// <summary>A demo controller as the server knows it: its id, and its setup line (empty for one that never connects).</summary>
public sealed record DemoThing(DemoController C, Guid Id, string SetupLine);
