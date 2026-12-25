using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>
/// A controller's REPORT over UDP (docs/PROTOCOL.md 5): its values by number,
/// turned into a report and handled by ReportThing - the same code as a
/// report over HTTPS. The answer is the wishes still open, by number, for
/// the ACK. A float that is not a number (a sensor that failed) says nothing
/// and is left out.
/// </summary>
public sealed class BoardReport
{
    private readonly ReportThing _report;

    public BoardReport(ReportThing report)
    {
        _report = report;
    }

    public async Task<Result<IReadOnlyList<ValueEntry>>> Handle(Thing t, IReadOnlyList<DeclaredValue> declared, IReadOnlyList<ValueEntry> entries)
    {
        List<ReportedProperty> properties = new List<ReportedProperty>();
        foreach (ValueEntry e in entries)
        {
            if (e.Number >= declared.Count)
            {
                continue;
            }

            string? text = e.Value.ToInvariant();
            if (text is null)
            {
                continue;
            }

            DeclaredValue d = declared[e.Number];
            properties.Add(new ReportedProperty(d.Device, d.Name, TypeOf(d.Kind), d.Writable ? "write" : "read", d.Unit, text));
        }

        Result<ReportAnswer> r = await _report.Handle(t, new ReportRequest(t.Board, t.Firmware, properties) { Via = "udp" });
        if (!r.Ok)
        {
            return r.Error!;
        }

        return Result<IReadOnlyList<ValueEntry>>.Success(Wishes(declared, r.Value!.Desired));
    }

    /// <summary>The wishes as SET's entries: by the number of their declared value; a wish for a value not declared, or that does not fit its kind, is left out.</summary>
    public static IReadOnlyList<ValueEntry> Wishes(IReadOnlyList<DeclaredValue> declared, IEnumerable<DesiredView> desired)
    {
        List<ValueEntry> entries = new List<ValueEntry>();
        foreach (DesiredView w in desired)
        {
            for (int i = 0; i < declared.Count && i <= byte.MaxValue; i++)
            {
                DeclaredValue d = declared[i];
                if (d.Device == w.Driver && d.Name == w.Name && d.Writable)
                {
                    WireValue? value = WireValue.FromInvariant(d.Kind, w.Value);
                    if (value is not null)
                    {
                        entries.Add(new ValueEntry((byte)i, value.Value));
                    }

                    break;
                }
            }
        }

        return entries;
    }

    /// <summary>
    /// Wishes numbered by one declaration, numbered by the next: each by its device and name, when that value is in the next one,
    /// writable and of the same kind; the others are let go.
    /// </summary>
    public static IReadOnlyList<ValueEntry> Renumber(IReadOnlyList<DeclaredValue> before, IReadOnlyList<DeclaredValue> after, IReadOnlyList<ValueEntry> wishes)
    {
        List<ValueEntry> entries = new List<ValueEntry>();
        foreach (ValueEntry w in wishes)
        {
            if (w.Number >= before.Count)
            {
                continue;
            }

            DeclaredValue was = before[w.Number];
            for (int i = 0; i < after.Count && i <= byte.MaxValue; i++)
            {
                DeclaredValue d = after[i];
                if (d.Device == was.Device && d.Name == was.Name)
                {
                    if (d.Writable && d.Kind == was.Kind)
                    {
                        entries.Add(new ValueEntry((byte)i, w.Value));
                    }

                    break;
                }
            }
        }

        return entries;
    }

    public static string TypeOf(ValueKind kind) => kind switch
    {
        ValueKind.Int => "int",
        ValueKind.Float => "float",
        ValueKind.Bool => "bool",
        _ => "text",
    };
}
