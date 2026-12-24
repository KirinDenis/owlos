namespace Owlos.Application;

/// <summary>The only pins a chip's I2C can be on (an ATmega's); an ESP32's I2C goes on any pins and has none.</summary>
public sealed class CatalogI2c
{
    public required int Sda { get; init; }
    public required int Scl { get; init; }
}
