namespace Owlos.PanelDemo;

/// <summary>One made-up time a demo controller was online: how it ended, and whether it began with a restart (and why).</summary>
public sealed record DemoSpan(DateTimeOffset Began, DateTimeOffset Ended, string EndReason, bool Restarted, string Reset);
