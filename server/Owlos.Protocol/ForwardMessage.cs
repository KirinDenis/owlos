namespace Owlos.Protocol;

/// <summary>FORWARD (docs/PROTOCOL.md 5): a child's packet, as it is, inside its gateway's session.</summary>
public sealed record ForwardMessage(ForwardLink Link, byte[] Address, byte[] Inner)
{
    public void Write(WireWriter w)
    {
        if (Address.Length != 6)
        {
            throw new ArgumentException("An address is 6 bytes.", nameof(Address));
        }

        w.U8((byte)Link).Bytes(Address).Bytes(Inner);
    }

    public static ForwardMessage Read(WireReader r)
    {
        byte link = r.U8();
        if (link != (byte)ForwardLink.EspNow && link != (byte)ForwardLink.Uart)
        {
            throw new ProtocolException($"No link {link}.");
        }

        return new ForwardMessage((ForwardLink)link, r.Bytes(6), r.Rest());
    }
}
