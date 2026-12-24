using K4os.Compression.LZ4;

namespace Owlos.Render;

/// <summary>
/// The frames of docs/PROTOCOL.md 8, byte for byte as ViewOwl makes them.
/// 0x03: the flag, the number of colours (1..255), the palette (each colour
/// 5-6-5, high byte first), the number of blocks (u16), then each block - a
/// u16 whose bit 15 says "stored as it is" and whose bits 14..0 are its
/// length, then its bytes: up to 4096 palette indices, LZ4-compressed (the
/// raw LZ4 block format) or stored when that is no smaller. 0x00: the flag,
/// then every pixel as it is. Integers are little-endian.
/// </summary>
public static class FrameCodec
{
    public const byte Raw = 0x00;
    public const byte PaletteLz4 = 0x03;
    public const int MaxColours = 255;

    /// <summary>Palette indices in one block; the controller's decoder has a buffer of this size.</summary>
    public const int BlockPixels = 4096;

    public const int Stored = 0x8000;

    /// <summary>A 0x03 frame of these palette indices (one byte a pixel, row after row).</summary>
    public static byte[] Encode(IReadOnlyList<ushort> palette, byte[] indices)
    {
        if (palette.Count < 1 || palette.Count > MaxColours)
        {
            throw new ArgumentException($"A palette of 1 to {MaxColours} colours, not {palette.Count}.", nameof(palette));
        }

        int blocks = (indices.Length + BlockPixels - 1) / BlockPixels;
        if (blocks > ushort.MaxValue)
        {
            throw new ArgumentException("Too many pixels for one frame.", nameof(indices));
        }

        using MemoryStream frame = new MemoryStream(indices.Length / 8 + 1024);
        frame.WriteByte(PaletteLz4);
        frame.WriteByte((byte)palette.Count);
        foreach (ushort c in palette)
        {
            frame.WriteByte((byte)(c >> 8));
            frame.WriteByte((byte)c);
        }

        U16(frame, blocks);
        byte[] packed = new byte[LZ4Codec.MaximumOutputSize(BlockPixels)];
        for (int b = 0; b < blocks; b++)
        {
            int at = b * BlockPixels;
            int length = Math.Min(BlockPixels, indices.Length - at);
            int size = LZ4Codec.Encode(indices, at, length, packed, 0, packed.Length, LZ4Level.L09_HC);
            if (size <= 0 || size >= length)
            {
                U16(frame, length | Stored);
                frame.Write(indices, at, length);
            }
            else
            {
                U16(frame, size);
                frame.Write(packed, 0, size);
            }
        }

        return frame.ToArray();
    }

    /// <summary>A 0x00 frame: every pixel as it is.</summary>
    public static byte[] EncodeRaw(ushort[] pixels)
    {
        byte[] frame = new byte[1 + pixels.Length * 2];
        frame[0] = Raw;
        for (int i = 0; i < pixels.Length; i++)
        {
            frame[1 + i * 2] = (byte)(pixels[i] >> 8);
            frame[2 + i * 2] = (byte)pixels[i];
        }

        return frame;
    }

    /// <summary>The pixels of a frame of so many pixels; FormatException when the bytes are not such a frame.</summary>
    public static ushort[] Decode(byte[] frame, int pixels)
    {
        if (frame.Length < 1)
        {
            throw new FormatException("An empty frame.");
        }

        ushort[] image = new ushort[pixels];
        if (frame[0] == Raw)
        {
            if (frame.Length != 1 + pixels * 2)
            {
                throw new FormatException($"A raw frame of {frame.Length} bytes for {pixels} pixels.");
            }

            for (int i = 0; i < pixels; i++)
            {
                image[i] = (ushort)((frame[1 + i * 2] << 8) | frame[2 + i * 2]);
            }

            return image;
        }

        if (frame[0] != PaletteLz4 || frame.Length < 2)
        {
            throw new FormatException($"A frame of kind 0x{frame[0]:x2}.");
        }

        int colours = frame[1];
        int at = 2 + colours * 2;
        if (colours < 1 || frame.Length < at + 2)
        {
            throw new FormatException("A frame that ends in its palette.");
        }

        ushort[] palette = new ushort[colours];
        for (int i = 0; i < colours; i++)
        {
            palette[i] = (ushort)((frame[2 + i * 2] << 8) | frame[3 + i * 2]);
        }

        int blocks = frame[at] | (frame[at + 1] << 8);
        at += 2;
        byte[] block = new byte[BlockPixels];
        int done = 0;
        for (int b = 0; b < blocks; b++)
        {
            if (frame.Length < at + 2)
            {
                throw new FormatException($"A frame that ends before its block {b}.");
            }

            int field = frame[at] | (frame[at + 1] << 8);
            at += 2;
            int size = field & 0x7FFF;
            int length = Math.Min(BlockPixels, pixels - done);
            if (length <= 0 || frame.Length < at + size)
            {
                throw new FormatException($"Block {b} is past the frame's pixels or its bytes.");
            }

            if ((field & Stored) != 0)
            {
                if (size != length)
                {
                    throw new FormatException($"Block {b} is stored with {size} bytes for {length} pixels.");
                }

                Buffer.BlockCopy(frame, at, block, 0, size);
            }
            else if (LZ4Codec.Decode(frame, at, size, block, 0, length) != length)
            {
                throw new FormatException($"Block {b} does not unpack to {length} pixels.");
            }

            for (int i = 0; i < length; i++)
            {
                if (block[i] >= colours)
                {
                    throw new FormatException($"A pixel of block {b} names colour {block[i]} of {colours}.");
                }

                image[done + i] = palette[block[i]];
            }

            at += size;
            done += length;
        }

        if (done != pixels || at != frame.Length)
        {
            throw new FormatException($"A frame of {done} pixels and {frame.Length - at} bytes over, for {pixels} pixels.");
        }

        return image;
    }

    private static void U16(Stream s, int value)
    {
        s.WriteByte((byte)value);
        s.WriteByte((byte)(value >> 8));
    }
}
