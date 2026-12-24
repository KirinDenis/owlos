using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// A display of a controller's wiring: its number there (the device of the
/// frames it is sent, docs/PROTOCOL.md 5), the device, its driver, and the
/// size of its picture as the display stands - its width and height options,
/// or its one size (a round 240x240) - Round and Mono as its driver says.
/// </summary>
public sealed record Display(byte Number, WiringDevice Device, CatalogDriver Driver, int Width, int Height, bool Round, bool Mono)
{
    /// <summary>The wiring's displays, in its order.</summary>
    public static IReadOnlyList<Display> Of(Catalog catalog, IReadOnlyList<WiringDevice> wiring)
    {
        List<Display> found = new List<Display>();
        for (int i = 0; i < wiring.Count && i <= byte.MaxValue; i++)
        {
            WiringDevice device = wiring[i];
            CatalogDriver? driver = catalog.Driver(device.Driver);
            if (driver is null || driver.Kind != CatalogDriver.Display)
            {
                continue;
            }

            int width = Option(device, driver, "width", driver.Size?.Width ?? 0);
            int height = Option(device, driver, "height", driver.Size?.Height ?? 0);
            if (width < 1 || height < 1)
            {
                continue;
            }

            found.Add(new Display((byte)i, device, driver, width, height, driver.Size?.Round ?? false, driver.Size?.Mono ?? false));
        }

        return found;
    }

    /// <summary>The display of this device id, or null.</summary>
    public static Display? Find(Catalog catalog, IReadOnlyList<WiringDevice> wiring, string deviceId) =>
        Of(catalog, wiring).FirstOrDefault(d => d.Device.Id == deviceId);

    /// <summary>The device's own option, else the driver's default, else the display's one size.</summary>
    private static int Option(WiringDevice device, CatalogDriver driver, string key, int fallback)
    {
        WiringOption? set = device.Options.FirstOrDefault(o => o.Key == key);
        if (set is not null)
        {
            return set.Value;
        }

        CatalogOption? option = driver.Option(key);
        return option?.Default ?? fallback;
    }
}
