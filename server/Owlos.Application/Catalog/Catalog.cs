using System.Text.Json;
using System.Text.Json.Serialization;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// The drivers, the chips and the boards OWLOS knows (catalog/,
/// docs/ARCHITECTURE.md 3), read once at start: the server checks every wiring
/// against them (WiringCheck), the panel builds its forms from them (GET
/// /api/catalog). A catalog that does not hold together - a pin list that does
/// not parse, a default an option does not allow, a board whose wiring does
/// not fit its chip - stops the start, naming what is wrong.
/// </summary>
public sealed class Catalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public IReadOnlyList<CatalogChip> Chips { get; }
    public IReadOnlyList<CatalogDriver> Drivers { get; }
    public IReadOnlyList<CatalogBoard> Boards { get; }

    public Catalog(IReadOnlyList<CatalogChip> chips, IReadOnlyList<CatalogDriver> drivers, IReadOnlyList<CatalogBoard> boards)
    {
        Chips = chips;
        Drivers = drivers;
        Boards = boards;
    }

    public CatalogChip? Chip(string? id) => Chips.FirstOrDefault(c => c.Id == id);

    public CatalogDriver? Driver(string? id) => Drivers.FirstOrDefault(d => d.Id == id);

    public CatalogBoard? Board(string? id) => Boards.FirstOrDefault(b => b.Id == id);

    /// <summary>The chips a controller can be (not a partner's).</summary>
    public IEnumerable<CatalogChip> ControllerChips => Chips.Where(c => !c.Partner);

    /// <summary>
    /// The files' text, checked; InvalidDataException names the first thing
    /// wrong. The boards are the panel's only: the firmware's tools leave them out.
    /// </summary>
    public static Catalog Parse(string chipsJson, string driversJson, string? boardsJson = null)
    {
        ChipsFile chips = JsonSerializer.Deserialize<ChipsFile>(chipsJson, Json) ?? throw new InvalidDataException("chips.json is empty.");
        DriversFile drivers = JsonSerializer.Deserialize<DriversFile>(driversJson, Json) ?? throw new InvalidDataException("drivers.json is empty.");
        IReadOnlyList<CatalogBoard> boards = Array.Empty<CatalogBoard>();
        if (boardsJson is not null)
        {
            boards = (JsonSerializer.Deserialize<BoardsFile>(boardsJson, Json) ?? throw new InvalidDataException("boards.json is empty.")).Boards;
        }

        Catalog c = new Catalog(chips.Chips, drivers.Drivers, boards);
        c.Check();
        c.CheckBoards();
        return c;
    }

    private void Check()
    {
        HashSet<string> chipIds = new HashSet<string>();
        foreach (CatalogChip chip in Chips)
        {
            if (!PropertyId.IsValid(chip.Id) || !chipIds.Add(chip.Id))
            {
                throw new InvalidDataException($"chips.json: '{chip.Id}' is not a chip id, or is there twice.");
            }

            HashSet<int> gpio = Pins(chip.Id, "gpio", chip.Gpio);
            foreach (string? list in new[] { chip.InputOnly, chip.Analog, chip.AnalogOnly, chip.Pwm })
            {
                if (!Pins(chip.Id, "a pin list", list).IsSubsetOf(gpio))
                {
                    throw new InvalidDataException($"chips.json: {chip.Id} names a pin it has not: '{list}'.");
                }
            }

            foreach (CatalogReserved r in chip.Reserved)
            {
                Pins(chip.Id, "reserved", r.Pins);
            }

            foreach (CatalogNote n in chip.Notes)
            {
                Pins(chip.Id, "notes", n.Pins);
            }
        }

        HashSet<string> driverIds = new HashSet<string>();
        foreach (CatalogDriver d in Drivers)
        {
            if (!PropertyId.IsValid(d.Id) || d.Id == WiringDevice.SystemId || !driverIds.Add(d.Id))
            {
                throw new InvalidDataException($"drivers.json: '{d.Id}' is not a driver id, or is there twice.");
            }

            if (d.Kind is not (CatalogDriver.Sensor or CatalogDriver.Actuator or CatalogDriver.Display or CatalogDriver.Link))
            {
                throw new InvalidDataException($"drivers.json: {d.Id} is of kind '{d.Kind}': sensor, actuator, display or link.");
            }

            CheckPins(d);
            CheckOptions(d);
            CheckValues(d);
        }
    }

    /// <summary>Every board fits its chip as a wiring the panel sent would: the same check, all its problems said.</summary>
    private void CheckBoards()
    {
        HashSet<string> ids = new HashSet<string>();
        foreach (CatalogBoard b in Boards)
        {
            if (!PropertyId.IsValid(b.Id) || !ids.Add(b.Id))
            {
                throw new InvalidDataException($"boards.json: '{b.Id}' is not a board id, or is there twice.");
            }

            if (string.IsNullOrWhiteSpace(b.Title))
            {
                throw new InvalidDataException($"boards.json: {b.Id} has no title.");
            }

            WiringResult r = WiringCheck.Check(this, b.Chip, b.Devices);
            if (!r.Ok)
            {
                IEnumerable<string> what = r.Problems.Select(p => p.Device.Length > 0 ? $"{p.Device}: {p.Message}" : p.Message);
                throw new InvalidDataException($"boards.json: {b.Id} does not fit its chip - {string.Join(" ", what)}");
            }
        }
    }

    private static void CheckPins(CatalogDriver d)
    {
        HashSet<string> roles = new HashSet<string>();
        foreach (CatalogPin p in d.Pins)
        {
            if (!PropertyId.IsValid(p.Role) || !roles.Add(p.Role))
            {
                throw new InvalidDataException($"drivers.json: {d.Id} has the pin role '{p.Role}' twice, or it is not a short word.");
            }

            foreach (string can in p.Can)
            {
                if (can is not (CatalogPin.In or CatalogPin.Out or CatalogPin.AnalogIn or CatalogPin.PwmOut))
                {
                    throw new InvalidDataException($"drivers.json: {d.Id}.{p.Role} can '{can}': in, out, analog or pwm.");
                }
            }

            if (p.Bus is not (null or "i2c" or "spi"))
            {
                throw new InvalidDataException($"drivers.json: {d.Id}.{p.Role} is on the bus '{p.Bus}': i2c or spi.");
            }
        }
    }

    private static void CheckOptions(CatalogDriver d)
    {
        HashSet<string> keys = new HashSet<string>();
        foreach (CatalogOption o in d.Options)
        {
            if (!PropertyId.IsValid(o.Key) || !keys.Add(o.Key))
            {
                throw new InvalidDataException($"drivers.json: {d.Id} has the option '{o.Key}' twice, or it is not a short word.");
            }

            if (!o.Allows(o.Default))
            {
                throw new InvalidDataException($"drivers.json: {d.Id}.{o.Key} does not allow its own default {o.Default}.");
            }
        }
    }

    private static void CheckValues(CatalogDriver d)
    {
        HashSet<string> names = new HashSet<string> { "state" };
        foreach (CatalogValue v in d.Values)
        {
            if (!PropertyId.IsValid(v.Name) || !names.Add(v.Name))
            {
                throw new InvalidDataException($"drivers.json: {d.Id} has the value '{v.Name}' twice (or it is 'state', which every device has).");
            }

            if (!PropertyValue.TryType(v.Type, out _) || !PropertyValue.TryAccess(v.Access, out _) || !PropertyValue.IsUnit(v.Unit))
            {
                throw new InvalidDataException($"drivers.json: {d.Id}.{v.Name} has a wrong type, access or unit.");
            }
        }
    }

    private static HashSet<int> Pins(string chip, string what, string? list)
    {
        try
        {
            return PinSet.Parse(list);
        }
        catch (FormatException e)
        {
            throw new InvalidDataException($"chips.json: {chip}, {what}: {e.Message}");
        }
    }
}
