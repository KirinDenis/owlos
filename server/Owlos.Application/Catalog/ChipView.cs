namespace Owlos.Application;

/// <summary>A chip as the browser gets it: every pin spelled out (ChipPinView), so the page parses no pin lists of its own.</summary>
public sealed record ChipView(string Id, string Title, bool Partner, IReadOnlyList<ChipPinView> Pins, CatalogI2c? I2c);
