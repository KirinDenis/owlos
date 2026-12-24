namespace Owlos.Protocol;

/// <summary>A controller's whole declaration: its values in order, their CRC, the parts it goes in.</summary>
public static class Declaration
{
    /// <summary>The CRC32 of the entries' bytes, part after part (the parts' own bytes left out).</summary>
    public static uint Crc(IReadOnlyList<DeclaredValue> values) => Crc32.Of(Entries(values));

    public static byte[] Entries(IReadOnlyList<DeclaredValue> values)
    {
        WireWriter w = new WireWriter();
        foreach (DeclaredValue v in values)
        {
            v.Write(w);
        }

        return w.ToArray();
    }

    /// <summary>The values again from the bytes of Entries (as the server keeps them).</summary>
    public static IReadOnlyList<DeclaredValue> FromEntries(byte[] entries)
    {
        WireReader r = new WireReader(entries);
        List<DeclaredValue> values = new List<DeclaredValue>();
        while (!r.AtEnd)
        {
            values.Add(DeclaredValue.Read(r));
        }

        return values;
    }

    /// <summary>The parts, each a body that fits maxBody.</summary>
    public static IReadOnlyList<DeclarePart> Split(IReadOnlyList<DeclaredValue> values, int maxBody)
    {
        List<List<DeclaredValue>> groups = new List<List<DeclaredValue>>();
        List<DeclaredValue> group = new List<DeclaredValue>();
        int size = 3;
        foreach (DeclaredValue v in values)
        {
            WireWriter one = new WireWriter();
            v.Write(one);
            if (group.Count > 0 && (size + one.Length > maxBody || group.Count == 255))
            {
                groups.Add(group);
                group = new List<DeclaredValue>();
                size = 3;
            }

            group.Add(v);
            size += one.Length;
        }

        groups.Add(group);
        List<DeclarePart> parts = new List<DeclarePart>();
        for (int i = 0; i < groups.Count; i++)
        {
            parts.Add(new DeclarePart((byte)i, (byte)groups.Count, groups[i]));
        }

        return parts;
    }
}
