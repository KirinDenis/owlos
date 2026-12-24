namespace Owlos.Application;

/// <summary>
/// A controller's wiring for the panel: its chip (ChipSaid: the controller
/// said it, so the person cannot change it), the devices, the notes of their
/// pins, and whether the controller runs it (OnBoard: its CRC is the one the
/// controller says).
/// </summary>
public sealed record WiringView(string Chip, bool ChipSaid, IReadOnlyList<DeviceView> Devices, IReadOnlyList<WiringNote> Notes, long Crc, long BoardCrc,
                                bool OnBoard);
