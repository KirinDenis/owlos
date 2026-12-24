namespace Owlos.Protocol;

/// <summary>ERROR (docs/PROTOCOL.md 5): a code and a short word for a person.</summary>
public sealed record ErrorMessage(ErrorCode Code, string Text)
{
    public void Write(WireWriter w) => w.U8((byte)Code).Str8(Text);

    public static ErrorMessage Read(WireReader r) => new((ErrorCode)r.U8(), r.Str8());

    /// <summary>
    /// A PLAIN ERROR in answer to a packet of answeredSize bytes, never larger
    /// than it (a forged source address must not turn the server into an
    /// amplifier): the text is cut, or left out, to fit.
    /// </summary>
    public static byte[] PlainFor(ErrorCode code, string text, int answeredSize)
    {
        int room = answeredSize - Packets.HeaderSize - 2;
        string cut = text;
        while (cut.Length > 0 && System.Text.Encoding.UTF8.GetByteCount(cut) > Math.Max(0, Math.Min(room, 255)))
        {
            cut = cut.Substring(0, cut.Length - 1);
        }

        WireWriter w = new WireWriter();
        new ErrorMessage(code, cut).Write(w);
        return PlainPacket.Make(PacketType.Error, 0, 0, PacketFlags.None, w.Written);
    }
}
