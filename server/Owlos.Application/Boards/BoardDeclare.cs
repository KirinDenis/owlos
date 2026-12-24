using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>
/// A controller's DECLARE, whole (docs/PROTOCOL.md 5): its values by number.
/// They are checked as a report's are; kept, so the next HELLO with the same
/// CRC needs no new DECLARE; and the properties of values it no longer has
/// (a device that left its wiring) are removed - but the "sys" values, which
/// the server fills from the PING.
/// </summary>
public sealed class BoardDeclare
{
    private readonly Accounts _accounts;

    public BoardDeclare(Accounts accounts)
    {
        _accounts = accounts;
    }

    /// <summary>Null when kept; else what is wrong with it (the controller's firmware is).</summary>
    public async Task<string?> Handle(Thing t, IReadOnlyList<DeclaredValue> values)
    {
        string? wrong = Check(values);
        if (wrong is not null)
        {
            return wrong;
        }

        t.Declare(Declaration.Entries(values), Declaration.Crc(values));
        t.Heard(_accounts.Now);
        await _accounts.Things.SaveBoardSide(t);

        HashSet<string> declared = values.Select(v => v.Device + "." + v.Name).ToHashSet();
        List<ThingProperty> gone = (await _accounts.Things.Properties(t.Id))
            .Where(p => p.Driver != WiringDevice.SystemId && !declared.Contains(p.Driver + "." + p.Name))
            .ToList();
        if (gone.Count > 0)
        {
            await _accounts.Things.RemoveProperties(t.Id, gone);
        }

        return null;
    }

    public static string? Check(IReadOnlyList<DeclaredValue> values)
    {
        if (values.Count > Packets.MaxValues)
        {
            return $"{values.Count} values: {Packets.MaxValues} at most.";
        }

        HashSet<string> seen = new HashSet<string>();
        foreach (DeclaredValue v in values)
        {
            string key = v.Device + "." + v.Name;
            if (!PropertyId.IsValid(v.Device) || !PropertyId.IsValid(v.Name) || v.Device == WiringDevice.SystemId)
            {
                return $"'{key}' is not a value a controller may declare.";
            }

            if (!PropertyValue.IsUnit(v.Unit) || !seen.Add(key))
            {
                return $"{key}: a wrong unit, or declared twice.";
            }
        }

        return null;
    }
}
