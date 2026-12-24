namespace Owlos.Render;

/// <summary>The displays' 16-bit colour (docs/PROTOCOL.md 8): red 5 bits, green 6, blue 5, red at the top.</summary>
public static class Rgb565
{
    public static ushort Of(byte r, byte g, byte b) => (ushort)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3));

    /// <summary>The colour in 8 bits a channel, each channel's top bits repeated at the bottom (31 is 255).</summary>
    public static (byte R, byte G, byte B) Rgb(ushort colour)
    {
        int r = (colour >> 11) & 0x1F;
        int g = (colour >> 5) & 0x3F;
        int b = colour & 0x1F;
        return ((byte)((r << 3) | (r >> 2)), (byte)((g << 2) | (g >> 4)), (byte)((b << 3) | (b >> 2)));
    }
}
