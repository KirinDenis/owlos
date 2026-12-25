using System.ComponentModel.DataAnnotations;

namespace Owlos.Application;

/// <summary>
/// Boards (docs/ARCHITECTURE.md 4): the UDP gateway the controllers talk to,
/// and what their setup line tells them. A controller is offline, and its
/// session forgotten, after Things:OnlineSeconds without a packet.
/// </summary>
public sealed class BoardsOptions
{
    /// <summary>Off: no UDP socket; controllers report over HTTPS only.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The UDP port; the same number as the HTTP port by default, which is TCP.</summary>
    [Range(1, 65535)]
    public int Port { get; set; } = 8845;

    /// <summary>The address the socket listens on: "0.0.0.0" all of IPv4, "::" IPv6 and IPv4, "127.0.0.1" this computer only.</summary>
    public string Bind { get; set; } = "0.0.0.0";

    /// <summary>The host a controller's setup line names; empty: the host of Site:Url.</summary>
    public string PublicHost { get; set; } = "";

    /// <summary>The port a controller's setup line names; 0: Port (set it when a router forwards another port to this one).</summary>
    [Range(0, 65535)]
    public int PublicPort { get; set; }

    /// <summary>A controller sends a PING this often: it keeps the way through a home router open, so a wish goes out at once.</summary>
    [Range(5, 3600)]
    public int PingSeconds { get; set; } = 20;

    /// <summary>Sessions at once; a HELLO past it is answered "busy".</summary>
    [Range(1, 60_000)]
    public int MaxSessions { get; set; } = 1000;

    /// <summary>
    /// Packets outside a session one network (an IPv4 address, an IPv6 /64) may send in a second; past it they are dropped until
    /// the next second. A session's own packets are never counted (README.md 6), and a board never blocks an address (3).
    /// </summary>
    [Range(1, 100_000)]
    public int PacketsPerSecond { get; set; } = 200;

    /// <summary>HELLOs one network may send in a minute: each one costs a lookup in the database.</summary>
    [Range(1, 100_000)]
    public int HellosPerMinute { get; set; } = 60;

    /// <summary>A controller's links (its online record) are erased this many days after they ended.</summary>
    [Range(1, 3650)]
    public int KeepLinksDays { get; set; } = 365;

    public TimeSpan Ping => TimeSpan.FromSeconds(PingSeconds);
}
