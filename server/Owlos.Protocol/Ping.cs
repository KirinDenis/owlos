namespace Owlos.Protocol;

/// <summary>PING (docs/PROTOCOL.md 5): the controller is here, and how it is.</summary>
public sealed record Ping(uint Uptime, uint Heap, uint HeapMin, sbyte Rssi, byte Channel, byte[] Ip, string Ssid, byte[] Bssid, short Temp,
                          IReadOnlyList<FrameShown> Frames)
{
    /// <summary>Temp when the chip has no thermometer.</summary>
    public const short NoTemp = short.MinValue;

    public void Write(WireWriter w)
    {
        if (Ip.Length != 4 || Bssid.Length != 6)
        {
            throw new ArgumentException("An IPv4 address is 4 bytes, a BSSID 6.");
        }

        w.U32(Uptime).U32(Heap).U32(HeapMin).I8(Rssi).U8(Channel).Bytes(Ip).Str8(Ssid).Bytes(Bssid).I16(Temp);
        w.U8((byte)Frames.Count);
        foreach (FrameShown f in Frames)
        {
            w.U8(f.Device).U32(f.Crc);
        }
    }

    public static Ping Read(WireReader r)
    {
        uint uptime = r.U32();
        uint heap = r.U32();
        uint heapMin = r.U32();
        sbyte rssi = r.I8();
        byte channel = r.U8();
        byte[] ip = r.Bytes(4);
        string ssid = r.Str8();
        byte[] bssid = r.Bytes(6);
        short temp = r.I16();
        int count = r.U8();
        List<FrameShown> frames = new List<FrameShown>(count);
        for (int i = 0; i < count; i++)
        {
            frames.Add(new FrameShown(r.U8(), r.U32()));
        }

        return new Ping(uptime, heap, heapMin, rssi, channel, ip, ssid, bssid, temp, frames);
    }
}
