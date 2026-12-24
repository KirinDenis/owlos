using Owlos.Protocol;

namespace Owlos.Server.Boards;

/// <summary>A HELLO waiting for the HELLO worker: the packet, its header, and the way it came (a gateway's session for a child).</summary>
public sealed record HelloItem(byte[] Packet, PacketHeader Header, BoardPath Path);
