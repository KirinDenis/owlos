using Owlos.Application;
using Owlos.Infrastructure;

namespace Owlos.PanelDemo;

/// <summary>
/// The demo's house: a kitchen that is the gateway of the balcony (ESP-NOW),
/// a living room with a little screen on the same I2C bus as its sensor, a
/// greenhouse with an Arduino on a UART whose soil probe does not answer, a
/// garage that is off at night, a workshop added but never connected, and a
/// bedroom with an OWLOS Air Quality board, wired as the panel's Board picks it.
/// </summary>
public static class DemoHouse
{
    public static readonly IReadOnlyList<DemoController> Controllers = new List<DemoController>
    {
        new("kitchen", "Kitchen", "esp32", "ESP32 DevKitC", 0x11, -58, null, DemoStory.PowerCut, 22.4, new List<DeviceRequest>
        {
            Own("air", "dht", "Air", Pins(("data", 4)), Options(("model", 22), ("every", 10))),
            Own("light", "relay", "Worktop light", Pins(("out", 26)), Options(("invert", 1))),
        }),
        new("living", "Living room", "esp32s3", "ESP32-S3 DevKitC-1", 0x12, -49, null, DemoStory.Steady, 21.3, new List<DeviceRequest>
        {
            Own("air", "bme280", "Air", Pins(("sda", 8), ("scl", 9)), Options(("address", 118))),
            Own("sofa", "motion", "Sofa", Pins(("in", 5)), Options()),
            Own("shelf", "ssd1306", "Shelf screen", Pins(("sda", 8), ("scl", 9)), Options(("address", 60))),
        }),
        new("balcony", "Balcony", "esp32c3", "ESP32-C3 SuperMini", 0x13, -82, "kitchen", DemoStory.Drops, 3.5, new List<DeviceRequest>
        {
            Own("outside", "ds18b20", "Outside", Pins(("data", 4)), Options()),
        }),
        new("greenhouse", "Greenhouse", "esp32", "ESP32 DevKitC", 0x14, -67, null, DemoStory.Panic, 18.0, new List<DeviceRequest>
        {
            Own("arduino", "partner", "Arduino Uno", Pins(("tx", 17), ("rx", 16)), Options(("board", 1))),
            Own("air", "dht", "Air", Pins(("data", 4)), Options(("model", 22))),
            OnPartner("soil", "analog", "Soil", Pins(("in", 14)), Options()),
            OnPartner("pump", "relay", "Pump", Pins(("out", 7)), Options(("invert", 1))),
        }),
        new("garage", "Garage", "esp32", "ESP32 DevKitC", 0x15, -72, null, DemoStory.Nights, 11.5, new List<DeviceRequest>
        {
            Own("air", "dht", "Air", Pins(("data", 4)), Options(("model", 11))),
            Own("door", "button", "Door", Pins(("in", 27)), Options()),
        }),
        new("workshop", "Workshop", "esp32", "", 0x16, 0, null, DemoStory.Never, 15.0, new List<DeviceRequest>()),
        // Displays only: the server draws what they show (docs/ARCHITECTURE.md 8). Both on one SPI bus.
        new("hall", "Hall", "esp32", "ESP32 DevKitC", 0x17, -55, null, DemoStory.Steady, 20.5, new List<DeviceRequest>
        {
            Own("panel", "ili9486", "Hall panel", Pins(("sclk", 18), ("mosi", 23), ("cs", 5), ("dc", 2), ("rst", 4), ("bl", 15)), Options()),
            Own("round", "gc9a01", "Door clock", Pins(("sclk", 18), ("mosi", 23), ("cs", 13), ("dc", 12), ("rst", 14)), Options()),
        }),
        new("bedroom", "Bedroom", "esp32", "OWLOS Air Quality", 0x18, -61, null, DemoStory.Steady, 20.5, Known("air_quality")),
    };

    /// <summary>The controller whose firmware was built with its screen: it draws that display itself.</summary>
    public const string BuiltWithItsScreen = "bedroom";

    /// <summary>The device whose sensor does not answer (its state is no_answer): the panel's fault.</summary>
    public const string Silent = "greenhouse.soil";

    private static DeviceRequest Own(string id, string driver, string title, Dictionary<string, int> pins, Dictionary<string, int> options) =>
        new(id, driver, title, "own", pins, options);

    private static DeviceRequest OnPartner(string id, string driver, string title, Dictionary<string, int> pins, Dictionary<string, int> options) =>
        new(id, driver, title, "partner", pins, options);

    /// <summary>The wiring of a board OWLOS knows (catalog/boards.json), the same the panel's Board fills in.</summary>
    private static IReadOnlyList<DeviceRequest> Known(string board) =>
        CatalogFiles.Beside().Board(board)?.Devices ?? throw new InvalidOperationException($"the catalog has no board '{board}'");

    private static Dictionary<string, int> Pins(params (string Role, int Gpio)[] pins) => pins.ToDictionary(p => p.Role, p => p.Gpio);

    private static Dictionary<string, int> Options(params (string Key, int Value)[] options) => options.ToDictionary(o => o.Key, o => o.Value);
}
