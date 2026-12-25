namespace Owlos.Protocol;

/// <summary>ERROR (docs/PROTOCOL.md 5): a code and a short word for a person.</summary>
public sealed record ErrorMessage(ErrorCode Code, string Text)
{
    public void Write(WireWriter w) => w.U8((byte)Code).Str8(Text);

    public static ErrorMessage Read(WireReader r) => new((ErrorCode)r.U8(), r.Str8());

    /// <summary>
    /// A PLAIN ERROR in answer to a packet of answeredSize bytes, never larger
    /// than it (a forged source address must not turn the server into an
    /// amplifier): the text is cut, or left out, to fit. One that answers a
    /// HELLO says that HELLO's board nonce back after its text: the controller
    /// believes it, and not one that somebody else on the way made up.
    /// </summary>
    public static byte[] PlainFor(ErrorCode code, string text, int answeredSize, byte[]? helloNonce = null)
    {
        int room = answeredSize - Packets.HeaderSize - 2;
        if (helloNonce is not null)
        {
            room -= helloNonce.Length;
        }

        string cut = text;
        while (cut.Length > 0 && System.Text.Encoding.UTF8.GetByteCount(cut) > Math.Max(0, Math.Min(room, 255)))
        {
            cut = cut.Substring(0, cut.Length - 1);
        }

        WireWriter w = new WireWriter();
        new ErrorMessage(code, cut).Write(w);
        if (helloNonce is not null && room >= 0)
        {
            w.Bytes(helloNonce);
        }

        return PlainPacket.Make(PacketType.Error, 0, 0, PacketFlags.None, w.Written);
    }

    /// <summary>The HELLO nonce a PLAIN ERROR says back after its text; null when it says none.</summary>
    public static byte[]? NonceOf(WireReader r) => r.Left >= Packets.NonceSize ? r.Bytes(Packets.NonceSize) : null;
}
