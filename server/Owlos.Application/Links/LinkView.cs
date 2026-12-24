namespace Owlos.Application;

/// <summary>One link of a controller for the panel (ThingLink): when, how, and why it ended ("" while open).</summary>
public sealed record LinkView(DateTimeOffset Began, DateTimeOffset LastHeard, DateTimeOffset? Ended, string EndReason, bool Restarted, string Reset,
                              bool Fault, string Firmware, Guid? GatewayId, string Ssid, string Bssid, int Channel, string Ip, int Rssi, long Packets,
                              long Retries);
