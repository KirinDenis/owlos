using System.Globalization;

namespace Owlos.Application;

/// <summary>
/// A chip of catalog/chips.json: its GPIOs and what each can do, as PinSet
/// lists. A partner chip (an Arduino's) is only ever on the other end of a
/// controller's UART; its fixed I2C pins are in I2c, its pin labels ("A0") in Names.
/// </summary>
public sealed class CatalogChip
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public bool Partner { get; init; }
    public required string Gpio { get; init; }
    /// <summary>Pins that can only be inputs (no output driver).</summary>
    public string? InputOnly { get; init; }
    /// <summary>Pins with an analog input.</summary>
    public string? Analog { get; init; }
    /// <summary>Pins that are only analog inputs (the Nano's A6, A7).</summary>
    public string? AnalogOnly { get; init; }
    /// <summary>Pins that can make PWM; null: every output pin can (an ESP32's LEDC).</summary>
    public string? Pwm { get; init; }
    public CatalogI2c? I2c { get; init; }
    public IReadOnlyDictionary<string, string>? Names { get; init; }
    public IReadOnlyList<CatalogReserved> Reserved { get; init; } = Array.Empty<CatalogReserved>();
    public IReadOnlyList<CatalogNote> Notes { get; init; } = Array.Empty<CatalogNote>();

    /// <summary>"GPIO 4", or a partner's own label: "D4", "A0".</summary>
    public string NameOf(int gpio)
    {
        string number = gpio.ToString(CultureInfo.InvariantCulture);
        if (Names is not null && Names.TryGetValue(number, out string? name))
        {
            return name;
        }

        return Partner ? "D" + number : "GPIO " + number;
    }
}
