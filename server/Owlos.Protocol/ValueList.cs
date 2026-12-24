namespace Owlos.Protocol;

/// <summary>The body of a REPORT and a SET (docs/PROTOCOL.md 5): a count, then each value's number and its bytes.</summary>
public sealed record ValueList(IReadOnlyList<ValueEntry> Entries)
{
    public static readonly ValueList Empty = new ValueList(Array.Empty<ValueEntry>());

    public void Write(WireWriter w)
    {
        w.U8((byte)Entries.Count);
        foreach (ValueEntry e in Entries)
        {
            w.U8(e.Number);
            e.Value.Write(w);
        }
    }

    /// <summary>kindOf: the declared kind of a number, null when that number was never declared (then the rest cannot be read).</summary>
    public static ValueList Read(WireReader r, Func<byte, ValueKind?> kindOf)
    {
        int count = r.U8();
        List<ValueEntry> entries = new List<ValueEntry>(count);
        for (int i = 0; i < count; i++)
        {
            byte number = r.U8();
            ValueKind? kind = kindOf(number);
            if (kind is null)
            {
                throw new ProtocolException($"Value {number} was never declared.");
            }

            entries.Add(new ValueEntry(number, WireValue.Read(r, kind.Value)));
        }

        return new ValueList(entries);
    }

    /// <summary>Lists that each fit maxBody (and 255 entries).</summary>
    public static IReadOnlyList<ValueList> Split(IReadOnlyList<ValueEntry> entries, int maxBody)
    {
        List<ValueList> lists = new List<ValueList>();
        List<ValueEntry> list = new List<ValueEntry>();
        int size = 1;
        foreach (ValueEntry e in entries)
        {
            WireWriter one = new WireWriter();
            one.U8(e.Number);
            e.Value.Write(one);
            if (list.Count > 0 && (size + one.Length > maxBody || list.Count == 255))
            {
                lists.Add(new ValueList(list));
                list = new List<ValueEntry>();
                size = 1;
            }

            list.Add(e);
            size += one.Length;
        }

        if (list.Count > 0 || lists.Count == 0)
        {
            lists.Add(new ValueList(list));
        }

        return lists;
    }
}
