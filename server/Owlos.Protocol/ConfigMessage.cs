namespace Owlos.Protocol;

/// <summary>CONFIG (docs/PROTOCOL.md 5): new intervals (0: keep); with RESTART the controller restarts after its ACK.</summary>
public sealed record ConfigMessage(ushort PingSeconds, ushort ReportSeconds)
{
    public void Write(WireWriter w) => w.U16(PingSeconds).U16(ReportSeconds);

    public static ConfigMessage Read(WireReader r) => new(r.U16(), r.U16());
}
