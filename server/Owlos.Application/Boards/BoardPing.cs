using System.Globalization;
using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>
/// A controller's PING (docs/PROTOCOL.md 5): where it is goes into its link
/// (network, access point, channel, its address at home, signal), its health
/// into the values of its built-in device "sys" - through ReportThing, so they
/// have a history and graphs as any sensor.
/// </summary>
public sealed class BoardPing
{
    private readonly ReportThing _report;
    private readonly ILinks _links;

    public BoardPing(ReportThing report, ILinks links)
    {
        _report = report;
        _links = links;
    }

    public async Task<Result<ReportAnswer>> Handle(Thing t, ThingLink link, Ping p)
    {
        link.Placed(BoardHello.Label(p.Ssid), Bssid(p.Bssid), p.Channel, Ip(p.Ip), p.Rssi);
        await _links.Update(link);

        List<ReportedProperty> sys = new List<ReportedProperty>
        {
            Int("uptime", "s", p.Uptime),
            Int("heap", "B", p.Heap),
            Int("heap_min", "B", p.HeapMin),
        };
        if (p.Rssi != 0)
        {
            sys.Add(Int("rssi", "dBm", p.Rssi));
        }

        if (p.Temp != Ping.NoTemp)
        {
            sys.Add(new ReportedProperty(WiringDevice.SystemId, "temp", "float", "read", "C", (p.Temp / 10.0).ToString(CultureInfo.InvariantCulture)));
        }

        return await _report.Handle(t, new ReportRequest(t.Board, t.Firmware, sys) { Via = "udp" });
    }

    private static ReportedProperty Int(string name, string unit, long value) =>
        new(WiringDevice.SystemId, name, "int", "read", unit, value.ToString(CultureInfo.InvariantCulture));

    public static string Ip(byte[] ip) => ip.All(b => b == 0) ? "" : string.Join(".", ip.Select(b => b.ToString(CultureInfo.InvariantCulture)));

    public static string Bssid(byte[] bssid) => bssid.All(b => b == 0) ? "" : BoardHello.Mac(bssid);
}
