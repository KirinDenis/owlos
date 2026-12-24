namespace Owlos.Protocol;

/// <summary>WELCOME's sealed part (docs/PROTOCOL.md 5): the time, the intervals, the wiring the server has.</summary>
public sealed record Welcome(ulong Time, ushort PingSeconds, ushort ReportSeconds, uint Wiring, bool Declare)
{
    public void Write(WireWriter w) => w.U64(Time).U16(PingSeconds).U16(ReportSeconds).U32(Wiring).U8(Declare ? (byte)1 : (byte)0);

    public static Welcome Read(WireReader r) => new(r.U64(), r.U16(), r.U16(), r.U32(), r.U8() != 0);
}
