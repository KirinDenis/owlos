namespace Owlos.Protocol;

/// <summary>One value in a DECLARE: its device and name, its type, whether a person may set it, its unit.</summary>
public sealed record DeclaredValue(string Device, string Name, ValueKind Kind, bool Writable, string Unit)
{
    public void Write(WireWriter w) => w.Str8(Device).Str8(Name).U8((byte)Kind).U8(Writable ? (byte)1 : (byte)0).Str8(Unit);

    public static DeclaredValue Read(WireReader r)
    {
        string device = r.Str8();
        string name = r.Str8();
        byte kind = r.U8();
        if (kind > (byte)ValueKind.Bool)
        {
            throw new ProtocolException($"{device}.{name}: no value kind {kind}.");
        }

        byte access = r.U8();
        if (access > 1)
        {
            throw new ProtocolException($"{device}.{name}: access is 0 or 1, not {access}.");
        }

        return new DeclaredValue(device, name, (ValueKind)kind, access == 1, r.Str8());
    }
}
