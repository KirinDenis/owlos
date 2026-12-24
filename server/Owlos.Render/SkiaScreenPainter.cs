using Owlos.Application;
using Owlos.Protocol;
using SkiaSharp;

namespace Owlos.Render;

/// <summary>
/// IScreenPainter with SkiaSharp: the picture is drawn in full colour
/// (ScreenArt), turned into the displays' 5-6-5, brought down to 255
/// colours at most (PaletteCut) and packed (FrameCodec). A one-colour
/// display is drawn in two colours with no smoothing, so its palette is
/// those two. The PNG of a frame is made from the frame itself: the panel
/// shows exactly what the display is sent.
/// </summary>
public sealed class SkiaScreenPainter : IScreenPainter
{
    /// <summary>
    /// On a one-colour display a pixel is lit from half of full brightness up: 3R + 6G + B of its 8-bit values, at
    /// most 2550. Nothing there is drawn smooth, its letters neither (Letters.Font), so no pixel falls between.
    /// </summary>
    private const int LitFrom = 1280;

    public ScreenFrame Paint(ScreenPicture picture)
    {
        if (picture.Width < 1 || picture.Height < 1)
        {
            throw new ArgumentException($"A picture of {picture.Width}x{picture.Height}.", nameof(picture));
        }

        SKImageInfo info = new SKImageInfo(picture.Width, picture.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using SKBitmap bitmap = new SKBitmap(info);
        using (SKCanvas canvas = new SKCanvas(bitmap))
        {
            new ScreenArt(canvas, picture).Draw();
            canvas.Flush();
        }

        ushort[] pixels = Pixels(bitmap, picture.Mono);
        (ushort[] palette, byte[] indices) = PaletteCut.Of(pixels);
        byte[] bytes = FrameCodec.Encode(palette, indices);
        return new ScreenFrame(picture.Width, picture.Height, bytes, Crc32.Of(bytes));
    }

    public byte[] Png(ScreenFrame frame)
    {
        ushort[] pixels = FrameCodec.Decode(frame.Bytes, frame.Width * frame.Height);
        SKImageInfo info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using SKBitmap bitmap = new SKBitmap(info);
        Span<byte> rgba = bitmap.GetPixelSpan();
        for (int i = 0; i < pixels.Length; i++)
        {
            (byte r, byte g, byte b) = Rgb565.Rgb(pixels[i]);
            rgba[i * 4] = r;
            rgba[i * 4 + 1] = g;
            rgba[i * 4 + 2] = b;
            rgba[i * 4 + 3] = 255;
        }

        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>The drawing in 5-6-5; on a one-colour display every pixel lit or dark.</summary>
    private static ushort[] Pixels(SKBitmap bitmap, bool mono)
    {
        ReadOnlySpan<byte> rgba = bitmap.GetPixelSpan();
        ushort[] pixels = new ushort[bitmap.Width * bitmap.Height];
        for (int i = 0; i < pixels.Length; i++)
        {
            byte r = rgba[i * 4];
            byte g = rgba[i * 4 + 1];
            byte b = rgba[i * 4 + 2];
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
