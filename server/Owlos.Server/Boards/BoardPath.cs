using System.Net;
using Owlos.Protocol;

namespace Owlos.Server.Boards;

/// <summary>
/// How a controller's packets reach it: straight to its address (the one its
/// last packet came from - its router's, as the internet sees it, held in
/// memory only), or inside a FORWARD of its gateway's session, by the link
/// and the address the child has there (docs/PROTOCOL.md 5).
/// </summary>
public sealed record BoardPath(IPEndPoint? Address, BoardSession? Gateway, ForwardLink Link, byte[] ChildAddress)
{
    public static BoardPath Direct(IPEndPoint address) => new(address, null, ForwardLink.EspNow, Array.Empty<byte>());

    public static BoardPath Via(BoardSession gateway, ForwardLink link, byte[] childAddress) => new(null, gateway, link, childAddress);

    /// <summary>The largest packet this way carries: a FORWARD takes its own header, tag, link and address from the gateway's packet.</summary>
    public int MaxPacket => Gateway is null ? Packets.MaxPacket : Packets.MaxPacket - Packets.ForwardOverhead;
}
