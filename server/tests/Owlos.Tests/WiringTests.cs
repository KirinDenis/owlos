using Owlos.Application;
using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Tests;

// docs/ARCHITECTURE.md 3: one firmware, the wiring from the panel - the catalog and the rules a wiring keeps.

public class CatalogTests
{
    [Fact]
    public void The_catalog_of_the_repository_holds_together()
    {
        Catalog c = Harness.Catalog;                                              // CatalogFiles.Beside() checked it already
        Assert.Contains(c.Chips, x => x.Id == "esp32s3" && !x.Partner);
        Assert.Contains(c.Chips, x => x.Id == "atmega328p" && x.Partner);
        Assert.All(c.Drivers, d => Assert.DoesNotContain(d.Values, v => v.Name == "state"));
        Assert.Equal(CatalogDriver.Display, c.Driver("ili9486")!.Kind);
    }

    [Fact]
    public void Pin_lists_read_numbers_and_ranges()
    {
        Assert.Equal(new[] { 0, 1, 2, 5, 7, 8 }, PinSet.Parse("0-2, 5,7-8").OrderBy(n => n));
        Assert.Empty(PinSet.Parse(""));
        Assert.Throws<FormatException>(() => PinSet.Parse("3-1"));
        Assert.Throws<FormatException>(() => PinSet.Parse("a"));
    }

    [Fact]
    public void A_catalog_whose_option_refuses_its_own_default_is_refused()
    {
        string chips = """{ "chips": [ { "id": "esp32", "title": "ESP32", "gpio": "0-39" } ] }""";
        string drivers = """{ "drivers": [ { "id": "x", "kind": "sensor", "title": "X", "options": [ { "key": "every", "title": "E", "default": 0, "min": 1, "max": 9 } ] } ] }""";
        InvalidDataException e = Assert.Throws<InvalidDataException>(() => Catalog.Parse(chips, drivers));
        Assert.Contains("x.every", e.Message);
    }

    [Fact]
    public void A_catalog_with_a_word_it_does_not_know_is_refused()
    {
        string chips = """{ "chips": [ { "id": "esp32", "title": "ESP32", "gpio": "0-39", "inputs": "34-39" } ] }""";
        string drivers = """{ "drivers": [] }""";
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => Catalog.Parse(chips, drivers));    // a typo is not ignored
    }

    [Fact]
    public void The_air_quality_board_is_a_wiring_that_fits_its_chip()
    {
        CatalogBoard b = Harness.Catalog.Board("air_quality")!;
        Assert.Equal("esp32", b.Chip);
        WiringResult r = WiringCheck.Check(Harness.Catalog, b.Chip, b.Devices);
        Assert.True(r.Ok);
        Assert.Equal(new[] { "air", "climate", "board", "gas", "co", "light", "screen", "boot" }, r.Devices.Select(d => d.Id));
        // three inputs of one converter, on the I2C bus the CCS811 and the HDC1080 share
        Assert.Equal(new[] { 1, 2, 3 }, r.Devices.Where(d => d.Driver == "ads1x15").Select(d => d.Options.Single(o => o.Key == "channel").Value));
        Assert.All(r.Devices.Where(d => d.Pins.Any(p => p.Role == "sda")), d => Assert.Contains(new WiringPin("sda", 21), d.Pins));
        Assert.Contains(r.Notes, n => n.Device == "boot");                     // GPIO 0 is the BOOT button's strapping pin
    }

    [Fact]
    public void The_e32r35t_board_is_a_wiring_that_fits_its_chip()
    {
        CatalogBoard b = Harness.Catalog.Board("e32r35t")!;
        Assert.Equal("esp32", b.Chip);
        WiringResult r = WiringCheck.Check(Harness.Catalog, b.Chip, b.Devices);
        Assert.True(r.Ok);
        Assert.Equal(new[] { "screen", "boot" }, r.Devices.Select(d => d.Id));
        WiringDevice screen = r.Devices[0];
        Assert.Equal("st7796", screen.Driver);
        Assert.Equal(CatalogDriver.Display, Harness.Catalog.Driver("st7796")!.Kind);
        // the HSPI pins and the backlight on 27, no reset pin: the panel's reset is the chip's EN
        Assert.Equal(new[] { new WiringPin("sclk", 14), new WiringPin("mosi", 13), new WiringPin("cs", 15), new WiringPin("dc", 2), new WiringPin("bl", 27) },
                     screen.Pins);
        Assert.Contains(screen.Options, o => o.Key == "rotation" && o.Value == 1);    // 1: the measured MADCTL 0xE8 (firmware/main/screens.c)
    }

    [Fact]
    public void A_controllers_values_come_in_its_wirings_order()
    {
        // the Air Quality's room thermometer is wired before the one its board warms: the list's card heads with the room's
        Thing t = Thing.Enrol(Guid.NewGuid(), Guid.NewGuid(), "Bedroom", new byte[32], new byte[1], DateTimeOffset.UnixEpoch);
        WiringResult r = WiringCheck.Check(Harness.Catalog, "esp32", Harness.Catalog.Board("air_quality")!.Devices);
        t.Rewire(r.Devices, 1);
        ThingProperty P(string device, string name) =>
            new(t.Id, device, name, PropertyType.Float, PropertyAccess.Read, "C", "20", DateTimeOffset.UnixEpoch, null, null, null);
        List<ThingProperty> ordered = ListCards.InWiringOrder(t, new[] { P("sys", "rssi"), P("board", "temperature"), P("climate", "temperature"), P("gone", "x") });
        Assert.Equal(new[] { "climate", "board", "gone", "sys" }, ordered.Select(p => p.Driver));
    }

    [Fact]
    public void A_board_that_does_not_fit_its_chip_stops_the_start()
    {
        string chips = """{ "chips": [ { "id": "esp32", "title": "ESP32", "gpio": "0-19, 21-23, 25-27, 32-39", "inputOnly": "34-39" } ] }""";
        string drivers = """{ "drivers": [ { "id": "relay", "kind": "actuator", "title": "Relay", "pins": [ { "role": "out", "title": "Out", "can": ["out"] } ] } ] }""";
        string boards = """{ "boards": [ { "id": "b", "title": "B", "chip": "esp32", "devices": [ { "id": "r", "driver": "relay", "pins": { "out": 34 } } ] } ] }""";
        InvalidDataException e = Assert.Throws<InvalidDataException>(() => Catalog.Parse(chips, drivers, boards));
        Assert.Contains("boards.json: b does not fit its chip - r:", e.Message);  // GPIO 34 is an input only
        Assert.Empty(Catalog.Parse(chips, drivers).Boards);                     // the firmware's tools read no boards
    }
}

public class WiringCheckTests
{
    private static DeviceRequest Dht(string id, int pin) => new(id, "dht", "", null, new Dictionary<string, int> { ["data"] = pin }, null);

    private static WiringResult Check(string chip, params DeviceRequest[] devices) => WiringCheck.Check(Harness.Catalog, chip, devices);

    [Fact]
    public void A_good_wiring_gets_its_options_filled_in()
    {
        WiringResult r = Check("esp32", Dht("dht1", 4));
        Assert.True(r.Ok);
        WiringDevice d = Assert.Single(r.Devices);
        Assert.Equal(new WiringPin("data", 4), Assert.Single(d.Pins));
        Assert.Contains(new WiringOption("model", 22), d.Options);                // the catalog's default
        Assert.Contains(new WiringOption("every", 10), d.Options);
    }

    [Fact]
    public void A_pin_the_chip_has_not_is_refused()
    {
        WiringResult r = Check("esp32", Dht("dht1", 24));                          // the ESP32 has no GPIO 24
        WiringProblem p = Assert.Single(r.Problems);
        Assert.Equal(("dht1", "pins.data"), (p.Device, p.Field));
    }

    [Fact]
    public void The_flash_pins_are_refused_and_say_why()
    {
        WiringProblem p = Assert.Single(Check("esp32", Dht("dht1", 6)).Problems);
        Assert.Contains("flash", p.Message);
    }

    [Fact]
    public void An_input_only_pin_is_no_output()
    {
        DeviceRequest relay = new("relay1", "relay", "", null, new Dictionary<string, int> { ["out"] = 34 }, null);
        WiringProblem p = Assert.Single(Check("esp32", relay).Problems);
        Assert.Contains("input only", p.Message);
    }

    [Fact]
    public void An_analog_sensor_needs_an_analog_pin()
    {
        DeviceRequest a = new("soil", "analog", "", null, new Dictionary<string, int> { ["in"] = 4 }, null);
        Assert.True(Check("esp32s3", a).Ok);                                       // GPIO 4 has an ADC on the S3...
        DeviceRequest b = new("soil", "analog", "", null, new Dictionary<string, int> { ["in"] = 12 }, null);
        Assert.Contains("analog", Assert.Single(Check("esp32s3", b).Problems).Message);   // ...GPIO 12 has none
    }

    [Fact]
    public void One_pin_is_one_device()
    {
        WiringResult r = Check("esp32", Dht("dht1", 4), Dht("dht2", 4));
        WiringProblem p = Assert.Single(r.Problems);
        Assert.Equal("dht2", p.Device);
        Assert.Contains("dht1", p.Message);
    }

    [Fact]
    public void Devices_on_one_I2C_bus_share_its_pins()
    {
        Dictionary<string, int> bus = new() { ["sda"] = 21, ["scl"] = 22 };
        DeviceRequest bme = new("air", "bme280", "", null, bus, null);
        DeviceRequest oled = new("oled", "ssd1306", "", null, bus, null);
        Assert.True(Check("esp32", bme, oled).Ok);
        DeviceRequest crossed = new("light", "bh1750", "", null, new Dictionary<string, int> { ["sda"] = 22, ["scl"] = 21 }, null);
        Assert.False(Check("esp32", bme, crossed).Ok);                           // the same pins in the other roles are not one bus
    }

    [Fact]
    public void A_missing_pin_and_a_pin_the_driver_has_not_are_both_said()
    {
        DeviceRequest r = new("air", "bme280", "", null, new Dictionary<string, int> { ["sda"] = 21, ["clk"] = 22 }, null);
        IReadOnlyList<WiringProblem> problems = Check("esp32", r).Problems;
        Assert.Contains(problems, p => p.Field == "pins.clk");
        Assert.Contains(problems, p => p.Field == "pins.scl");
    }

    [Fact]
    public void An_option_out_of_its_range_is_refused()
    {
        DeviceRequest d = Dht("dht1", 4) with { Options = new Dictionary<string, int> { ["model"] = 33 } };
        WiringProblem p = Assert.Single(Check("esp32", d).Problems);
        Assert.Equal("options.model", p.Field);
    }

    [Fact]
    public void Ids_are_short_words_once_each_and_never_sys()
    {
        Assert.Equal("id", Assert.Single(Check("esp32", Dht("Dht 1", 4)).Problems).Field);
        Assert.Equal("id", Assert.Single(Check("esp32", Dht("sys", 4)).Problems).Field);
        Assert.Equal("id", Assert.Single(Check("esp32", Dht("a", 4), Dht("a", 5)).Problems).Field);
    }

    [Fact]
    public void A_strapping_pin_is_allowed_with_its_note()
    {
        WiringResult r = Check("esp32", Dht("dht1", 12));
        Assert.True(r.Ok);
        Assert.Contains(r.Notes, n => n.Gpio == 12 && n.Note.Contains("strapping"));
    }

    [Fact]
    public void An_adc2_pin_is_no_analog_input_and_carries_no_note_for_a_digital_one()
    {
        DeviceRequest probe = new("soil", "analog", "", null, new Dictionary<string, int> { ["in"] = 4 }, null);
        Assert.Equal("pins.in", Assert.Single(Check("esp32", probe).Problems).Field);   // ADC2 reads nothing while WiFi is on
        Assert.Empty(Check("esp32", Dht("dht1", 4)).Notes);                              // a DHT on it is told nothing about it
        ChipPinView pin4 = CatalogView.Of(Harness.Catalog).Chips.Single(c => c.Id == "esp32").Pins.Single(p => p.Gpio == 4);
        Assert.Null(pin4.Note);
        Assert.False(pin4.Analog);
    }

    [Fact]
    public void Devices_on_the_partner_need_a_partner_and_its_own_pins()
    {
        DeviceRequest onPartner = new("dht1", "dht", "", "partner", new Dictionary<string, int> { ["data"] = 7 }, null);
        Assert.Equal("place", Assert.Single(Check("esp32", onPartner).Problems).Field);
        DeviceRequest partner = new("uno", "partner", "", null, new Dictionary<string, int> { ["tx"] = 17, ["rx"] = 16 }, null);
        WiringResult r = Check("esp32", partner, onPartner);
        Assert.True(r.Ok);
        Assert.Equal(WiringDevice.PartnerPins, r.Devices[1].Place);
        DeviceRequest i2cWrong = new("air", "bme280", "", "partner", new Dictionary<string, int> { ["sda"] = 4, ["scl"] = 5 }, null);
        Assert.Contains(Check("esp32", partner, i2cWrong).Problems, p => p.Message.Contains("A4"));   // the Uno's SDA is A4 only
    }

    [Fact]
    public void The_partner_pins_and_the_controller_pins_do_not_clash()
    {
        DeviceRequest partner = new("uno", "partner", "", null, new Dictionary<string, int> { ["tx"] = 17, ["rx"] = 16 }, null);
        DeviceRequest mine = Dht("dht1", 4);
        DeviceRequest theirs = new("dht2", "dht", "", "partner", new Dictionary<string, int> { ["data"] = 4 }, null);
        Assert.True(Check("esp32", partner, mine, theirs).Ok);                   // GPIO 4 and D4 are two pins
    }

    [Fact]
    public void A_wiring_is_for_a_controller_chip()
    {
        Assert.Equal("chip", Assert.Single(Check("atmega328p", Dht("dht1", 4)).Problems).Field);
        Assert.Equal("chip", Assert.Single(Check("esp99", Dht("dht1", 4)).Problems).Field);
    }

    [Fact]
    public void The_bytes_of_a_wiring_are_what_the_controller_decodes()
    {
        WiringResult r = Check("esp32", Dht("dht1", 4));
        IReadOnlyList<WiredDevice> back = Owlos.Protocol.Wiring.Decode(WiringBytes.Of(r.Devices));
        Assert.Equal("dht1", back[0].Id);
        Assert.Equal((byte)4, back[0].Pins[0].Gpio);
        Assert.Equal(0, WiringBytes.Crc(Array.Empty<WiringDevice>()));          // no devices: no wiring, as the controller says it
        Assert.NotEqual(0, WiringBytes.Crc(r.Devices));
    }
}

public class SetWiringTests
{
    private static async Task<(Harness H, Authed Me, ThingWithToken T)> Thing(string chip = "esp32")
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        Authed me = await h.Authed(token);
        ThingWithToken t = (await h.EnrolThing().Handle(me, new EnrolRequest("Kitchen", chip), h.Caller)).Value!;
        return (h, me, t);
    }

    [Fact]
    public async Task A_wiring_is_kept_and_goes_out_to_the_controller()
    {
        (Harness h, Authed me, ThingWithToken t) = await Thing();
        using LiveSubscription live = h.Live.Subscribe(null);
        DeviceRequest dht = new("dht1", "dht", "Window", null, new Dictionary<string, int> { ["data"] = 4 }, null);
        Result<WiringOutcome> r = await h.SetWiring().Handle(me, t.Thing.Id, new WiringRequest(null, new[] { dht }), h.Caller);
        Assert.True(r.Ok);
        Assert.Empty(r.Value!.Problems);
        Assert.False(r.Value.Wiring!.OnBoard);                                   // the controller has not taken it yet
        Thing kept = (await h.Things.ById(t.Thing.Id))!;
        Assert.Equal("Window", Assert.Single(kept.Wiring).Title);
        Assert.NotEqual(0, kept.WiringCrc);
        Assert.True(live.Reader.TryRead(out LiveEvent? e));
        Assert.Equal(LiveKind.Wiring, e!.Kind);
    }

    [Fact]
    public async Task A_wrong_wiring_keeps_nothing_and_says_every_problem()
    {
        (Harness h, Authed me, ThingWithToken t) = await Thing();
        DeviceRequest a = new("a", "dht", "", null, new Dictionary<string, int> { ["data"] = 6 }, null);
        DeviceRequest b = new("b", "nosuch", "", null, null, null);
        WiringOutcome o = (await h.SetWiring().Handle(me, t.Thing.Id, new WiringRequest(null, new[] { a, b }), h.Caller)).Value!;
        Assert.Null(o.Wiring);
        Assert.Equal(2, o.Problems.Count);
        Assert.Empty((await h.Things.ById(t.Thing.Id))!.Wiring);
    }

    [Fact]
    public async Task Without_a_chip_there_is_no_wiring()
    {
        (Harness h, Authed me, ThingWithToken t) = await Thing(chip: "");
        WiringOutcome o = (await h.SetWiring().Handle(me, t.Thing.Id, new WiringRequest(null, Array.Empty<DeviceRequest>()), h.Caller)).Value!;
        Assert.Equal("chip", Assert.Single(o.Problems).Field);
        WiringOutcome chosen = (await h.SetWiring().Handle(me, t.Thing.Id, new WiringRequest("esp32c3", Array.Empty<DeviceRequest>()), h.Caller)).Value!;
        Assert.Equal("esp32c3", chosen.Wiring!.Chip);
    }

    [Fact]
    public async Task Another_persons_controller_is_not_found()
    {
        (Harness h, Authed _, ThingWithToken t) = await Thing();
        (User _, string other) = await h.Person("other@example.com");
        Result<WiringOutcome> r = await h.SetWiring().Handle(await h.Authed(other), t.Thing.Id, new WiringRequest(null, null), h.Caller);
        Assert.Equal(Errors.NotFound, r.Error?.Code);
    }
}
