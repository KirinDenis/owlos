namespace Owlos.Application;

/// <summary>A device of a wiring as the panel gets it: the same shape it sends (DeviceRequest), with every option filled in.</summary>
public sealed record DeviceView(string Id, string Driver, string Title, string Place, IReadOnlyDictionary<string, int> Pins,
                                IReadOnlyDictionary<string, int> Options);
