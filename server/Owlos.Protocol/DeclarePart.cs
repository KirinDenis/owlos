namespace Owlos.Protocol;

/// <summary>DECLARE (docs/PROTOCOL.md 5): one part of the controller's values; the parts number the values on from 0.</summary>
public sealed record DeclarePart(byte Part, byte Parts, IReadOnlyList<DeclaredValue> Values)
{
    public void Write(WireWriter w)
    {
        w.U8(Part).U8(Parts).U8((byte)Values.Count);
        foreach (DeclaredValue v in Values)
        {
            v.Write(w);
        }
    }

    public static DeclarePart Read(WireReader r)
    {
        byte part = r.U8();
        byte parts = r.U8();
        if (parts == 0 || part >= parts)
        {
            throw new ProtocolException($"Part {part} of {parts}.");
        }

        int count = r.U8();
        List<DeclaredValue> values = new List<DeclaredValue>(count);
        for (int i = 0; i < count; i++)
        {
            values.Add(DeclaredValue.Read(r));
        }

        return new DeclarePart(part, parts, values);
    }
}
