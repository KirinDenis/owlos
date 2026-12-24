namespace Owlos.FakeBoard;

/// <summary>What a board's loop handles: a packet that came, a child's packet to forward, its leave.</summary>
public abstract record BoardItem;

public sealed record InPacket(byte[] Packet) : BoardItem;

public sealed record OutForward(byte[] Address, byte[] Packet) : BoardItem;

/// <summary>The board goes (deep sleep, switched off): a last PING with BYE.</summary>
public sealed record LeaveItem : BoardItem;

/// <summary>The board restarts: a new boot, HELLO again.</summary>
public sealed record RestartItem : BoardItem;

/// <summary>A new firmware written to it, built with these screens: it starts again with them.</summary>
public sealed record FlashedItem(IReadOnlyList<BoardScreen> Screens) : BoardItem;
