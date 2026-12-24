using Owlos.Application;

namespace Owlos.PanelDemo;

/// <summary>
/// One controller of the demo house: what the panel is told (its name, chip and
/// wiring), what its fake board says (its board, the last byte of its MAC and
/// of its address, its signal), the gateway it talks through (Via, another's
/// Key), its room's warmth (C) and how its past week went.
/// </summary>
public sealed record DemoController(string Key, string Name, string Chip, string Board, byte Last, int Rssi, string? Via, DemoStory Story,
                                    double Warmth, IReadOnlyList<DeviceRequest> Devices);
