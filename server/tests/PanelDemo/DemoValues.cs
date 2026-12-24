using Owlos.Application;
using Owlos.FakeBoard;
using Owlos.Protocol;

namespace Owlos.PanelDemo;

/// <summary>
/// The numbers of the demo house as smooth functions of the time: a room is
/// warmest at three in the afternoon, the pressure drifts over two days, the
/// soil dries from its watering at seven, the bedroom's air grows stale in
/// the night until its window opens at half past seven. The same function draws the made-up
/// past (DemoHistory) and the live values, so the graphs meet the now without
/// a step.
/// </summary>
public static class DemoValues
{
    /// <summary>A read value of a demo device at a moment; null for a value the demo leaves as it is (a wish, a text).</summary>
    public static double? At(DemoController c, string device, string name, DateTimeOffset at)
    {
        double hour = LocalHour(at);
        // -1 at three in the night, +1 at three in the afternoon.
        double day = Math.Sin(2 * Math.PI * (hour - 9) / 24);
        double hours = at.ToUnixTimeMilliseconds() / 3_600_000.0;
        // A slow wobble of about 17 minutes, different in each room.
        double wobble = Math.Sin(2 * Math.PI * hours / 0.29 + c.Last);
        double noise = Noise(c.Last * 131 + device.Length * 17 + name.Length, at.ToUnixTimeSeconds() / 10);
        switch (name)
        {
            case "temperature":
            {
                bool outside = c.Warmth < 8;
                double swing = outside ? 4.2 : 1.1;
                // An Air Quality board's own sensor sits in the warmth of its board.
                double board = device == "board" ? 4.5 : 0;
                return Math.Round(c.Warmth + board + swing * day + 0.12 * wobble + 0.04 * noise, 2);
            }

            case "humidity":
                return Math.Round(52 - (device == "board" ? 12 : 0) - 7 * day - 0.4 * wobble + 0.3 * noise, 1);
            case "eco2":
                return Math.Round(StaleAir(hour) + 9 * noise);
            case "tvoc":
                return Math.Round((StaleAir(hour) - 400) / 6 + 3 * noise);
            case "pressure":
                return Math.Round(1013.2 + 3.1 * Math.Sin(2 * Math.PI * hours / 52) + 0.05 * noise, 1);
            case "volts" when device == "gas":
                return Math.Round(0.1 + 0.02 * (StaleAir(hour) - 400) / 1000 + 0.002 * noise, 3);
            case "volts" when device == "co":
                return Math.Round(0.15 + 0.003 * noise, 3);
            case "volts" when device == "light":
                return Math.Round(0.9 + 2.1 * Math.Max(0, Math.Sin(Math.PI * (hour - 6.5) / 13)) + 0.01 * noise, 3);
            case "volts":
            {
                double sinceWatering = (hour + 24 - 7) % 24;
                return Math.Round(1.05 + 0.025 * sinceWatering + 0.004 * noise, 3);
            }

            case "raw":
                return Math.Round((At(c, device, "volts", at) ?? 0) / 3.3 * 4095);
            case "motion":
            {
                // Someone on the sofa now and then while the house is awake: 40 seconds at a time.
                bool awake = hour >= 7 && hour < 23.5;
                return awake && Noise(c.Last * 7 + 3, at.ToUnixTimeSeconds() / 40) > 0.82 ? 1 : 0;
            }

            case "pressed":
                return 0;
            case "presses":
                // The garage door is opened about every three hours of the day; a board's BOOT button, never.
                return device == "door" ? Math.Floor(Math.Max(0, hour - 7) / 3) : 0;
            case "online":
                return 1;
            default:
                return null;
        }
    }

    /// <summary>
    /// The bedroom's eCO2 (ppm) by the hour: it climbs from a little over 600 at
    /// eleven at night to about 1,400 by half past seven, the window opens and
    /// in a quarter of an hour the air is fresh, then the day adds a little.
    /// </summary>
    private static double StaleAir(double hour)
    {
        double night = (hour + 24 - 23) % 24;
        if (night < 8.5)
        {
            return 605 + 95 * night;
        }

        double sinceOpen = hour - 7.5;
        if (sinceOpen < 0.25)
        {
            return 1412 - (1412 - 450) * sinceOpen / 0.25;
        }

        return 450 + 10 * sinceOpen;
    }

    /// <summary>A switch's made-up past (DemoHistory only): the worktop light in the evening, the pump for ten minutes at seven.</summary>
    public static double? WishAt(DemoController c, string device, string name, DateTimeOffset at)
    {
        double hour = LocalHour(at);
        if (c.Key == "kitchen" && device == "light" && name == "on")
        {
            return (hour >= 18.5 && hour < 23) || (hour >= 6.5 && hour < 7.5) ? 1 : 0;
        }

        if (c.Key == "greenhouse" && device == "pump" && name == "on")
        {
            return hour >= 7 && hour < 7 + 10.0 / 60 ? 1 : 0;
        }

        return null;
    }

    /// <summary>
    /// What a board declares when it keeps a wiring: every value its devices'
    /// drivers have (catalog/drivers.json) and each device's state, as a real
    /// board's drivers would - so a wiring changed in the panel gets values too.
    /// </summary>
    public static IReadOnlyList<BoardValue> Of(DemoController c, IReadOnlyList<WiredDevice> devices, Catalog catalog, DateTimeOffset now)
    {
        List<BoardValue> values = new List<BoardValue>();
        foreach (WiredDevice d in devices)
        {
            bool silent = c.Key + "." + d.Id == DemoHouse.Silent;
            values.Add(new BoardValue(new DeclaredValue(d.Id, "state", ValueKind.Text, false, ""), WireValue.OfText(silent ? "no_answer" : "ok")));
            CatalogDriver? driver = catalog.Driver(d.Driver);
            if (driver is null || silent)
            {
                continue;
            }

            foreach (CatalogValue v in driver.Values)
            {
                ValueKind kind = KindOf(v.Type);
                bool writable = v.Access != "read";
                double start = writable ? Starting(v) : At(c, d.Id, v.Name, now) ?? 0;
                values.Add(new BoardValue(new DeclaredValue(d.Id, v.Name, kind, writable, v.Unit), Wire(kind, start)));
            }
        }

        return values;
    }

    /// <summary>The WiFi signal its PINGs said at a moment (dBm): its own, give or take a little.</summary>
    public static int SignalAt(DemoController c, DateTimeOffset at) => c.Rssi + (int)Math.Round(2.5 * Noise(c.Last * 3 + 1, at.ToUnixTimeSeconds() / 300));

    public static WireValue Wire(ValueKind kind, double value)
    {
        switch (kind)
        {
            case ValueKind.Bool:
                return WireValue.OfBool(value != 0);
            case ValueKind.Int:
                return WireValue.OfInt((int)Math.Round(value));
            case ValueKind.Float:
                return WireValue.OfFloat((float)value);
            default:
                return WireValue.OfText("");
        }
    }

    public static ValueKind KindOf(string type)
    {
        switch (type)
        {
            case "bool":
                return ValueKind.Bool;
            case "int":
                return ValueKind.Int;
            case "float":
                return ValueKind.Float;
            default:
                return ValueKind.Text;
        }
    }

    /// <summary>A value a person sets, before anyone has: off, or a level of 80 for a screen's brightness.</summary>
    private static double Starting(CatalogValue v) => v.Name == "brightness" ? 80 : v.Min ?? 0;

    private static double LocalHour(DateTimeOffset at)
    {
        DateTimeOffset local = TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local);
        return local.Hour + local.Minute / 60.0 + local.Second / 3600.0;
    }

    /// <summary>A number from -1 to 1 that is the same for the same seed and step (a small integer hash).</summary>
    private static double Noise(long seed, long step)
    {
        ulong x = unchecked((ulong)(step * 2654435761L) ^ ((ulong)seed << 32));
        x ^= x >> 33;
        x = unchecked(x * 0xFF51AFD7ED558CCDUL);
        x ^= x >> 33;
        return x % 2001 / 1000.0 - 1.0;
    }
}
