namespace Owlos.Application;

/// <summary>Where the value of a tile on a controller's own screen comes from (docs/PROTOCOL.md 8, its settings).</summary>
public static class TileSource
{
    /// <summary>A tile that shows no value: a clock, a text.</summary>
    public const byte None = 0;

    /// <summary>A value of the controller the display is wired to: it shows it at once, from its own devices.</summary>
    public const byte Own = 1;

    /// <summary>A value of another controller: the server sends it.</summary>
    public const byte Other = 2;
}
