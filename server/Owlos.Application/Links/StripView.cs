namespace Owlos.Application;

/// <summary>A controller's strip in the list: whether it is online now, and its times online in the window, oldest first.</summary>
public sealed record StripView(Guid Thing, bool Online, IReadOnlyList<StripSpan> Spans);
