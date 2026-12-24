using Owlos.Application;
using Owlos.Protocol;

namespace Owlos.Server.Boards;

/// <summary>What a session's loop handles, one at a time: a packet, the clock's tick, the news, a packet for its child, its end.</summary>
public abstract record SessionItem;

/// <summary>A packet of this session, and the way it came.</summary>
public sealed record PacketItem(byte[] Packet, PacketHeader Header, BoardPath Path) : SessionItem;

public sealed record TickItem(DateTimeOffset Now) : SessionItem;

public sealed record LiveItem(LiveEvent Event) : SessionItem;

/// <summary>A child's packet that goes out through this session (a FORWARD).</summary>
public sealed record ForwardOutItem(ForwardLink Link, byte[] Address, byte[] Packet) : SessionItem;

/// <summary>The session ends: its link with this reason (a LinkEnd word), or quietly (Reason null) when the link was ended elsewhere.</summary>
public sealed record StopItem(string? Reason) : SessionItem;
