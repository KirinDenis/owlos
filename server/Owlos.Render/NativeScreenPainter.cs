using Owlos.Application;
using Owlos.Protocol;

namespace Owlos.Render;

/// <summary>
/// IScreenPainter with the controllers' own C (owlscreen, server/native): the picture is drawn by owl_screen as
/// a controller draws it (docs/ARCHITECTURE.md 11.2), turned into the displays' 5-6-5, brought down to 255
/// colours at most (PaletteCut) and packed (FrameCodec). On a one-colour display every pixel is lit or dark,
/// so its palette is those two. The PNG of a frame is made from the frame itself: the panel shows exactly what
/// the display is sent.
/// </summary>
public sealed class NativeScreenPainter : IScreenPainter
{
    /// <summary>
    /// On a one-colour display a pixel is lit from half of full brightness up: 3R + 6G + B of its 8-bit values, at
    /// most 2550. owl_screen draws such a display in lit lines and letters, smooth only at their edges.
    /// </summary>
    private const int LitFrom = 1280;

    /// <summary>The widest and tallest display a controller drives (catalog/drivers.json), and the C draws.</summary>
    private const int MaxSide = 480;

    public ScreenFrame Paint(ScreenPicture picture)
    {
        if (picture.Width < 1 || picture.Height < 1 || picture.Width > MaxSide || picture.Height > MaxSide)
        {
            throw new ArgumentException($"A picture of {picture.Width}x{picture.Height}.", nameof(picture));
        }

        uint[] rgb = OwlScreen.Draw(PictureBytes.Of(picture), picture.Width * picture.Height);
        ushort[] pixels = Pixels(rgb, picture.Mono);
        (ushort[] palette, byte[] indices) = PaletteCut.Of(pixels);
        byte[] bytes = FrameCodec.Encode(palette, indices);
        return new ScreenFrame(picture.Width, picture.Height, bytes, Crc32.Of(bytes));
    }

    public byte[] Png(ScreenFrame frame)
    {
        ushort[] pixels = FrameCodec.Decode(frame.Bytes, frame.Width * frame.Height);
        byte[] rgb = new byte[pixels.Length * 3];
        for (int i = 0; i < pixels.Length; i++)
        {
            (byte r, byte g, byte b) = Rgb565.Rgb(pixels[i]);
            rgb[i * 3] = r;
            rgb[i * 3 + 1] = g;
            rgb[i * 3 + 2] = b;
        }

        return ScreenPng.Write(frame.Width, frame.Height, rgb);
    }

    /// <summary>The drawing in 5-6-5; on a one-colour display every pixel lit or dark.</summary>
    private static ushort[] Pixels(uint[] rgb, bool mono)
    {
        ushort[] pixels = new ushort[rgb.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            byte r = (byte)(rgb[i] >> 16);
            byte g = (byte)(rgb[i] >> 8);
            byte b = (byte)rgb[i];
            if (mono)
            {
                pixels[i] = r * 3 + g * 6 + b >= LitFrom ? (ushort)0xFFFF : (ushort)0;
            }
            else
            {
                pixels[i] = Rgb565.Of(r, g, b);
            }
        }

        return pixels;
    }
}
