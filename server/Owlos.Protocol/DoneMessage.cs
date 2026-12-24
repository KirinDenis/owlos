namespace Owlos.Protocol;

/// <summary>DONE (docs/PROTOCOL.md 5): every chunk of the transfer is in.</summary>
public sealed record DoneMessage(byte Transfer)
{
    public void Write(WireWriter w) => w.U8(Transfer);

    public static DoneMessage Read(WireReader r) => new(r.U8());
}
