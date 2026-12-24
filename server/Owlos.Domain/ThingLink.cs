namespace Owlos.Domain;

/// <summary>
/// One stretch of time a controller was online over UDP (docs/ARCHITECTURE.md
/// 5): from the HELLO that opened its session to its last packet, how it was
/// connected and why it ended. The panel's strip, its drops and its restarts
/// are made of these. The controller's address on the internet is not here:
/// the server keeps it in memory for the session only.
/// </summary>
public sealed class ThingLink
{
    public long Id { get; }
    public Guid ThingId { get; }
    public DateTimeOffset Began { get; }
    public DateTimeOffset LastHeard { get; private set; }
    /// <summary>Null while the link is open.</summary>
    public DateTimeOffset? Ended { get; private set; }
    /// <summary>One of LinkEnd's words; "" while the link is open.</summary>
    public string EndReason { get; private set; }
    /// <summary>The controller's boot counter in its HELLO.</summary>
    public long Boot { get; }
    /// <summary>This link began a new boot: the controller had restarted, and Reset says why (ResetReason).</summary>
    public bool Restarted { get; }
    public string Reset { get; }
    public string Firmware { get; }
    /// <summary>The gateway the controller came through; null: straight, over its own WiFi.</summary>
    public Guid? GatewayId { get; }
    /// <summary>The WiFi network's name, the access point's MAC and the channel, as its last PING said them.</summary>
    public string Ssid { get; private set; }
    public string Bssid { get; private set; }
    public int Channel { get; private set; }
    /// <summary>Its own address in its home network ("192.168.1.23"), never the one it has on the internet.</summary>
    public string Ip { get; private set; }
    /// <summary>The WiFi signal in its last PING, dBm.</summary>
    public int Rssi { get; private set; }
    /// <summary>The packets that came in this link, and how many of them were a message sent again (RETRY): the link's quality.</summary>
    public long Packets { get; private set; }
    public long Retries { get; private set; }

    public ThingLink(long id, Guid thingId, DateTimeOffset began, DateTimeOffset lastHeard, DateTimeOffset? ended, string endReason, long boot,
                     bool restarted, string reset, string firmware, Guid? gatewayId, string ssid, string bssid, int channel, string ip, int rssi,
                     long packets, long retries)
    {
        Id = id;
        ThingId = thingId;
        Began = began;
        LastHeard = lastHeard;
        Ended = ended;
        EndReason = endReason;
        Boot = boot;
        Restarted = restarted;
        Reset = reset;
        Firmware = firmware;
        GatewayId = gatewayId;
        Ssid = ssid;
        Bssid = bssid;
        Channel = channel;
        Ip = ip;
        Rssi = rssi;
        Packets = packets;
        Retries = retries;
    }

    public static ThingLink Open(Guid thingId, DateTimeOffset now, long boot, bool restarted, string reset, string firmware, Guid? gatewayId) =>
        new(0, thingId, now, now, null, "", boot, restarted, reset, firmware, gatewayId, "", "", 0, "", 0, 1, 0);

    public bool IsOpen => Ended is null;

    /// <summary>A packet of this link opened: the controller is still here.</summary>
    public void Heard(DateTimeOffset at, bool retry)
    {
        if (at > LastHeard)
        {
            LastHeard = at;
        }

        Packets++;
        if (retry)
        {
            Retries++;
        }
    }

    /// <summary>Where it is, as its PING says it.</summary>
    public void Placed(string ssid, string bssid, int channel, string ip, int rssi)
    {
        Ssid = ssid;
        Bssid = bssid;
        Channel = channel;
        Ip = ip;
        Rssi = rssi;
    }

    /// <summary>The link is over. A silent link ends at its last packet, not at the moment the server noticed.</summary>
    public void End(DateTimeOffset at, string reason)
    {
        if (Ended is not null)
        {
            return;
        }

        Ended = reason == LinkEnd.Silent ? LastHeard : at;
        EndReason = reason;
    }
}
