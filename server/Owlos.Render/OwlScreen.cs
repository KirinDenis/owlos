using System.Runtime.InteropServices;

namespace Owlos.Render;

/// <summary>
/// owlscreen, the controllers' screen drawing as a library (server/native: owlscreen.dll on Windows,
/// libowlscreen.so on Linux, built with Owlos.Render and put beside it). It draws one picture at a time, as a
/// controller does: its working rows are static, so the calls take turns.
/// </summary>
internal static partial class OwlScreen
{
    private const string Library = "owlscreen";

    private static readonly Lock Turn = new Lock();

    /// <summary>The picture of the bytes (PictureBytes) drawn whole: pixels of 0x00RRGGBB, row by row.</summary>
    public static uint[] Draw(byte[] picture, int pixels)
    {
        uint[] rgb = new uint[pixels];
        int result;
        lock (Turn)
        {
            if (owlscreen_version() != PictureBytes.Version)
            {
                throw new InvalidOperationException($"owlscreen reads pictures of version {owlscreen_version()}, not {PictureBytes.Version}.");
            }

            result = Draw(picture, rgb);
        }

        if (result != 0)
        {
            throw new InvalidOperationException(result == -1 ? "owlscreen could not read the picture." : "owlscreen had no room for the picture.");
        }

        return rgb;
    }

    private static unsafe int Draw(byte[] picture, uint[] rgb)
    {
        fixed (byte* bytes = picture)
        fixed (uint* px = rgb)
        {
            return owlscreen_draw(bytes, picture.Length, px, rgb.Length);
        }
    }

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    private static partial int owlscreen_version();

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    private static unsafe partial int owlscreen_draw(byte* bytes, int n, uint* px, int pixels);
}
