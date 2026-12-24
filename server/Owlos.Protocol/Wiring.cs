namespace Owlos.Protocol;

/// <summary>The bytes of a wiring (docs/PROTOCOL.md 6), what a transfer of kind 1 carries; its CRC32 is the wiring's CRC.</summary>
public static class Wiring
{
    public const byte Version = 1;

    public static byte[] Encode(IReadOnlyList<WiredDevice> devices)
    {
        if (devices.Count > 255)
        {
            throw new ArgumentException("A wiring holds 255 devices.", nameof(devices));
        }

        WireWriter w = new WireWriter();
        w.U8(Version).U8((byte)devices.Count);
        foreach (WiredDevice d in devices)
        {
            w.Str8(d.Id).Str8(d.Driver).U8(d.Place);
            w.U8((byte)d.Pins.Count);
            foreach (WiredPin p in d.Pins)
            {
                w.Str8(p.Role).U8(p.Gpio);
            }

            w.U8((byte)d.Options.Count);
            foreach (WiredOption o in d.Options)
            {
                w.Str8(o.Key).I32(o.Value);
            }
        }

        return w.ToArray();
    }

    public static IReadOnlyList<WiredDevice> Decode(byte[] bytes)
    {
        WireReader r = new WireReader(bytes);
        byte version = r.U8();
        if (version != Version)
        {
            throw new ProtocolException($"A wiring of version {version}.");
        }

        int count = r.U8();
        List<WiredDevice> devices = new List<WiredDevice>(count);
        for (int i = 0; i < count; i++)
        {
            string id = r.Str8();
            string driver = r.Str8();
            byte place = r.U8();
            int pinCount = r.U8();
            List<WiredPin> pins = new List<WiredPin>(pinCount);
            for (int p = 0; p < pinCount; p++)
            {
                pins.Add(new WiredPin(r.Str8(), r.U8()));
            }

            int optionCount = r.U8();
            List<WiredOption> options = new List<WiredOption>(optionCount);
            for (int o = 0; o < optionCount; o++)
            {
                options.Add(new WiredOption(r.Str8(), r.I32()));
            }

            devices.Add(new WiredDevice(id, driver, place, pins, options));
        }

        if (!r.AtEnd)
        {
            throw new ProtocolException($"{r.Left} bytes after the last device.");
        }

        return devices;
    }

    public static uint Crc(IReadOnlyList<WiredDevice> devices) => Crc32.Of(Encode(devices));
}
