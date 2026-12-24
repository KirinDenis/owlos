using System.Globalization;
using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>
/// The rules a wiring must keep before it goes to a controller
/// (docs/ARCHITECTURE.md 3): every device has a driver of the catalog, every
/// pin it needs and no other; each pin is the chip's, not reserved, able to
/// do what its role needs and nobody else's (a bus's pins are shared by the
/// devices on it); every option is allowed. Pins with a catch are allowed
/// and noted. All the problems are said at once, each where it is.
/// </summary>
public sealed class WiringCheck
{
    /// <summary>The most bytes a wiring may be: the controller keeps it in one flash record.</summary>
    public const int MaxBytes = 4000;

    public const string Own = "own";
    public const string Partner = "partner";

    private readonly Catalog _catalog;
    private readonly List<WiringProblem> _problems = new();
    private readonly List<WiringNote> _notes = new();

    /// <summary>Who has each pin, by place and GPIO: the device, the role, the bus.</summary>
    private readonly Dictionary<(int Place, int Gpio), (string Device, string Role, string? Bus)> _taken = new();

    private WiringCheck(Catalog catalog)
    {
        _catalog = catalog;
    }

    public static WiringResult Check(Catalog catalog, string chipId, IReadOnlyList<DeviceRequest>? devices)
    {
        WiringCheck c = new WiringCheck(catalog);
        List<WiringDevice> made = c.Run(chipId, devices ?? Array.Empty<DeviceRequest>());
        return new WiringResult(made, c._problems, c._notes);
    }

    private List<WiringDevice> Run(string chipId, IReadOnlyList<DeviceRequest> devices)
    {
        List<WiringDevice> made = new List<WiringDevice>();
        CatalogChip? chip = _catalog.Chip(chipId);
        if (chip is null || chip.Partner)
        {
            Problem("", "chip", $"'{chipId}' is not a chip a controller can be: {string.Join(", ", _catalog.ControllerChips.Select(x => x.Id))}.");
            return made;
        }

        if (devices.Count > WiringDevice.MaxDevices)
        {
            Problem("", "", $"A controller has {WiringDevice.MaxDevices} devices at most.");
            return made;
        }

        CatalogChip? partner = PartnerChip(devices);
        HashSet<string> ids = new HashSet<string>();
        for (int i = 0; i < devices.Count; i++)
        {
            WiringDevice? d = Device(devices[i], i, chip, partner, ids);
            if (d is not null)
            {
                made.Add(d);
            }
        }

        if (_problems.Count == 0)
        {
            CheckSize(made);
        }

        return made;
    }

    /// <summary>The partner's chip, from the one partner device's "board" option; null when there is no partner.</summary>
    private CatalogChip? PartnerChip(IReadOnlyList<DeviceRequest> devices)
    {
        List<DeviceRequest> partners = devices.Where(d => d.Driver == CatalogDriver.PartnerId).ToList();
        if (partners.Count == 0)
        {
            return null;
        }

        if (partners.Count > 1)
        {
            Problem(partners[1].Id ?? "", "driver", "A controller has one partner board at most.");
        }

        CatalogDriver? driver = _catalog.Driver(CatalogDriver.PartnerId);
        CatalogOption? board = driver?.Option("board");
        if (board?.Values is null)
        {
            return null;
        }

        int value = board.Default;
        if (partners[0].Options is { } options && options.TryGetValue("board", out int chosen))
        {
            value = chosen;
        }

        CatalogChoice? choice = board.Values.FirstOrDefault(v => v.Value == value);
        return choice?.Chip is null ? null : _catalog.Chip(choice.Chip);
    }

    private WiringDevice? Device(DeviceRequest r, int index, CatalogChip chip, CatalogChip? partner, HashSet<string> ids)
    {
        string name = string.IsNullOrEmpty(r.Id) ? "device " + (index + 1).ToString(CultureInfo.InvariantCulture) : r.Id;
        if (!PropertyId.IsValid(r.Id))
        {
            Problem(name, "id", "A device's id is a short word of small letters, digits and _, starting with a letter: dht1, kitchen_relay.");
            return null;
        }

        string id = r.Id!;
        if (id == WiringDevice.SystemId)
        {
            Problem(id, "id", "'sys' is the controller's own device (its health): give this one another id.");
            return null;
        }

        if (!ids.Add(id))
        {
            Problem(id, "id", $"Two devices are called {id}: each needs an id of its own.");
            return null;
        }

        if (!DisplayName.TryNormalize(r.Title, "", out string title))
        {
            Problem(id, "title", $"A title is {DisplayName.MaxLength} characters at most.");
        }

        CatalogDriver? driver = _catalog.Driver(r.Driver);
        if (driver is null)
        {
            Problem(id, "driver", $"There is no driver '{r.Driver}'.");
            return null;
        }

        int place = WiringDevice.OwnPins;
        if (r.Place == Partner)
        {
            place = WiringDevice.PartnerPins;
        }
        else if (r.Place is not (null or "" or Own))
        {
            Problem(id, "place", "A device is on the controller's own pins (own) or on its partner's (partner).");
            return null;
        }

        CatalogChip pinsOf = chip;
        if (place == WiringDevice.PartnerPins)
        {
            if (partner is null)
            {
                Problem(id, "place", "This device is on the partner's pins, but the wiring has no partner board: add one first.");
                return null;
            }

            if (driver.Kind is CatalogDriver.Display or CatalogDriver.Link)
            {
                Problem(id, "place", "A display or a link is wired to the controller itself, not to its partner.");
                return null;
            }

            pinsOf = partner;
        }

        List<WiringPin> pins = Pins(id, driver, place, pinsOf, r.Pins);
        List<WiringOption> options = Options(id, driver, r.Options);
        return new WiringDevice(id, driver.Id, title, place, pins, options);
    }

    private List<WiringPin> Pins(string id, CatalogDriver driver, int place, CatalogChip chip, IReadOnlyDictionary<string, int>? given)
    {
        List<WiringPin> pins = new List<WiringPin>();
        given ??= new Dictionary<string, int>();
        foreach (string role in given.Keys)
        {
            if (driver.Pin(role) is null)
            {
                Problem(id, "pins." + role, $"{driver.Id} has no pin '{role}': its pins are {string.Join(", ", driver.Pins.Select(p => p.Role))}.");
            }
        }

        HashSet<int> gpios = PinSet.Parse(chip.Gpio);
        foreach (CatalogPin pin in driver.Pins)
        {
            string field = "pins." + pin.Role;
            if (!given.TryGetValue(pin.Role, out int gpio))
            {
                if (!pin.Optional)
                {
                    Problem(id, field, $"Choose the pin for {pin.Title}.");
                }

                continue;
            }

            if (!gpios.Contains(gpio))
            {
                Problem(id, field, $"The {chip.Title} has no pin {gpio.ToString(CultureInfo.InvariantCulture)}.");
                continue;
            }

            string gpioName = chip.NameOf(gpio);
            CatalogReserved? reserved = chip.Reserved.FirstOrDefault(x => PinSet.Parse(x.Pins).Contains(gpio));
            if (reserved is not null)
            {
                Problem(id, field, $"{gpioName} cannot be used: {reserved.Why}.");
                continue;
            }

            string? cannot = Cannot(chip, pin, gpio);
            if (cannot is not null)
            {
                Problem(id, field, $"{gpioName} {cannot}; {pin.Title} needs {Needs(pin)}.");
                continue;
            }

            if (pin.Bus == "i2c" && chip.I2c is { } i2c)
            {
                int fixedPin = pin.Role == "sda" ? i2c.Sda : i2c.Scl;
                if (gpio != fixedPin)
                {
                    Problem(id, field, $"On the {chip.Title} {pin.Role.ToUpperInvariant()} is {chip.NameOf(fixedPin)} only.");
                    continue;
                }
            }

            if (!Take(id, pin, place, gpio, chip))
            {
                continue;
            }

            foreach (CatalogNote note in chip.Notes.Where(n => PinSet.Parse(n.Pins).Contains(gpio)))
            {
                _notes.Add(new WiringNote(id, pin.Role, gpio, $"{gpioName}: {note.Note}."));
            }

            pins.Add(new WiringPin(pin.Role, gpio));
        }

        return pins;
    }

    /// <summary>Why this GPIO cannot do what the role needs; null when it can.</summary>
    private static string? Cannot(CatalogChip chip, CatalogPin pin, int gpio)
    {
        bool inputOnly = PinSet.Parse(chip.InputOnly).Contains(gpio) || PinSet.Parse(chip.AnalogOnly).Contains(gpio);
        foreach (string can in pin.Can)
        {
            if (can == CatalogPin.Out && inputOnly)
            {
                return "is an input only";
            }

            if (can == CatalogPin.In && PinSet.Parse(chip.AnalogOnly).Contains(gpio))
            {
                return "is an analog input only";
            }

            if (can == CatalogPin.AnalogIn && !PinSet.Parse(chip.Analog).Contains(gpio))
            {
                return "has no analog input";
            }

            if (can == CatalogPin.PwmOut && (inputOnly || (chip.Pwm is not null && !PinSet.Parse(chip.Pwm).Contains(gpio))))
            {
                return "cannot make PWM";
            }
        }

        return null;
    }

    private static string Needs(CatalogPin pin) => pin.Can.Count == 0 ? "a pin" : string.Join(" and ", pin.Can.Select(c => c switch
    {
        CatalogPin.In => "an input",
        CatalogPin.Out => "an output",
        CatalogPin.AnalogIn => "an analog input",
        _ => "PWM",
    }));

    /// <summary>The pin is this device's now; false when another device has it - unless both are on one bus in the same role.</summary>
    private bool Take(string id, CatalogPin pin, int place, int gpio, CatalogChip chip)
    {
        if (_taken.TryGetValue((place, gpio), out (string Device, string Role, string? Bus) owner))
        {
            bool shared = pin.Bus is not null && owner.Bus == pin.Bus && owner.Role == pin.Role && owner.Device != id;
            if (!shared)
            {
                string mine = owner.Device == id ? "this device's" : owner.Device + "'s";
                Problem(id, "pins." + pin.Role, $"{chip.NameOf(gpio)} is already {mine} {owner.Role}: one pin, one device (only a bus's pins are shared).");
                return false;
            }

            return true;
        }

        _taken[(place, gpio)] = (id, pin.Role, pin.Bus);
        return true;
    }

    private List<WiringOption> Options(string id, CatalogDriver driver, IReadOnlyDictionary<string, int>? given)
    {
        List<WiringOption> options = new List<WiringOption>();
        given ??= new Dictionary<string, int>();
        foreach (string key in given.Keys)
        {
            if (driver.Option(key) is null)
            {
                Problem(id, "options." + key, $"{driver.Id} has no option '{key}'.");
            }
        }

        foreach (CatalogOption o in driver.Options)
        {
            int value = o.Default;
            if (given.TryGetValue(o.Key, out int chosen))
            {
                if (!o.Allows(chosen))
                {
                    Problem(id, "options." + o.Key, $"{o.Title}: {Allowed(o)}.");
                    continue;
                }

                value = chosen;
            }

            options.Add(new WiringOption(o.Key, value));
        }

        return options;
    }

    private static string Allowed(CatalogOption o)
    {
        if (o.Values is not null)
        {
            return "one of " + string.Join(", ", o.Values.Select(v => v.Title));
        }

        return $"{o.Min?.ToString(CultureInfo.InvariantCulture) ?? "any"} to {o.Max?.ToString(CultureInfo.InvariantCulture) ?? "any"}";
    }

    /// <summary>The values it would declare (each device's, its state, the sys device's five) and the bytes it takes.</summary>
    private void CheckSize(IReadOnlyList<WiringDevice> devices)
    {
        int values = 5;
        foreach (WiringDevice d in devices)
        {
            values += 1 + (_catalog.Driver(d.Driver)?.Values.Count ?? 0);
        }

        if (values > Packets.MaxValues)
        {
            Problem("", "", $"These devices would have {values} values; a controller has {Packets.MaxValues} at most.");
            return;
        }

        int size = WiringBytes.Of(devices).Length;
        if (size > MaxBytes)
        {
            Problem("", "", $"The wiring is {size} bytes; a controller keeps {MaxBytes} at most: fewer devices, or shorter ids.");
        }
    }

    private void Problem(string device, string field, string message) => _problems.Add(new WiringProblem(device, field, message));
}
