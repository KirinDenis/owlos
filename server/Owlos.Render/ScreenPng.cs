using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Owlos.Protocol;

namespace Owlos.Render;

/// <summary>
/// The PNG of a display's picture, as the panel shows it: 8 bits a channel of red, green and blue, every row
/// unfiltered, deflated. Read takes back the PNGs written here, for the checks that compare a picture with what
/// a board made of its frames.
/// </summary>
public static class ScreenPng
{
    private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    /// <summary>A PNG of width by height pixels, rgb their red, green and blue, row by row.</summary>
    public static byte[] Write(int width, int height, ReadOnlySpan<byte> rgb)
    {
        if (width < 1 || height < 1 || rgb.Length != width * height * 3)
        {
            throw new ArgumentException($"{rgb.Length} bytes for {width}x{height} pixels.", nameof(rgb));
        }

        using MemoryStream png = new MemoryStream();
        png.Write(Signature);

        byte[] head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        head[8] = 8;                                           // 8 bits a channel
        head[9] = 2;                                           // red, green, blue
        Chunk(png, "IHDR", head);

        using MemoryStream rows = new MemoryStream();
        using (ZLibStream z = new ZLibStream(rows, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (int y = 0; y < height; y++)
            {
                z.WriteByte(0);                                // the row unfiltered
                z.Write(rgb.Slice(y * width * 3, width * 3));
            }
        }

        Chunk(png, "IDAT", rows.ToArray());
        Chunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    /// <summary>A PNG written by Write: its size and its pixels' red, green and blue; null for any other.</summary>
    public static (int Width, int Height, byte[] Rgb)? Read(byte[] png)
    {
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual(Signature))
        {
            return null;
        }

        int width = 0;
        int height = 0;
        using MemoryStream data = new MemoryStream();
        int at = 8;
        while (at + 12 <= png.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            string type = Encoding.ASCII.GetString(png, at + 4, 4);
            if (length < 0 || at + 12 + length > png.Length)
            {
                return null;
            }

            ReadOnlySpan<byte> body = png.AsSpan(at + 8, length);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(body);
                height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                if (body[8] != 8 || body[9] != 2 || body[12] != 0)
                {
                    return null;
                }
            }
            else if (type == "IDAT")
            {
                data.Write(body);
            }

            at += 12 + length;
        }

        if (width < 1 || height < 1)
        {
            return null;
        }

        data.Position = 0;
        byte[] rows = new byte[height * (width * 3 + 1)];
        using (ZLibStream z = new ZLibStream(data, CompressionMode.Decompress))
        {
            z.ReadExactly(rows);
        }

        byte[] rgb = new byte[width * height * 3];
        for (int y = 0; y < height; y++)
        {
            int row = y * (width * 3 + 1);
            if (rows[row] != 0)
            {
                return null;
            }

            rows.AsSpan(row + 1, width * 3).CopyTo(rgb.AsSpan(y * width * 3));
        }

        return (width, height, rgb);
    }

    private static void Chunk(Stream png, string type, byte[] body)
    {
        byte[] head = new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(head, body.Length);
        Encoding.ASCII.GetBytes(type, head.AsSpan(4));
        png.Write(head);
        png.Write(body);
        byte[] crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32.End(Crc32.Add(Crc32.Add(Crc32.Start, head.AsSpan(4, 4)), body)));
        png.Write(crc);
    }
}
