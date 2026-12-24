using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>A wiring as the controller gets it (docs/PROTOCOL.md 6), and its CRC32 - in HELLO and WELCOME.</summary>
public static class WiringBytes
{
    public static IReadOnlyList<WiredDevice> Wired(IReadOnlyList<WiringDevice> devices) =>
        devices.Select(d => new WiredDevice(d.Id,
                                            d.Driver,
                                            (byte)d.Place,
                                            d.Pins.Select(p => new WiredPin(p.Role, (byte)p.Gpio)).ToList(),
                                            d.Options.Select(o => new WiredOption(o.Key, o.Value)).ToList()))
               .ToList();

    public static byte[] Of(IReadOnlyList<WiringDevice> devices) => Wiring.Encode(Wired(devices));

    /// <summary>The CRC32 of the bytes; 0 for no devices at all (a controller with no wiring says 0 too).</summary>
    public static long Crc(IReadOnlyList<WiringDevice> devices) => devices.Count == 0 ? 0 : Crc32.Of(Of(devices));
}
