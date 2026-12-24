using System.Buffers.Binary;
using System.Text;

namespace Owlos.Protocol;

/// <summary>Writes a body: little-endian numbers and str8 strings (docs/PROTOCOL.md 1).</summary>
public sealed class WireWriter
{
    private byte[] _bytes = new byte[64];
    private int _length;

    public int Length => _length;

    public ReadOnlySpan<byte> Written => _bytes.AsSpan(0, _length);

    public byte[] ToArray() => _bytes.AsSpan(0, _length).ToArray();

    public WireWriter U8(byte value)
    {
        Space(1)[0] = value;
        return this;
    }

    public WireWriter I8(sbyte value) => U8((byte)value);

    public WireWriter U16(ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(Space(2), value);
        return this;
    }

    public WireWriter I16(short value)
    {
        BinaryPrimitives.WriteInt16LittleEndian(Space(2), value);
        return this;
    }

    public WireWriter U32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(Space(4), value);
        return this;
    }

    public WireWriter I32(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(Space(4), value);
        return this;
    }

    public WireWriter U64(ulong value)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(Space(8), value);
        return this;
    }

    public WireWriter F32(float value)
    {
        BinaryPrimitives.WriteSingleLittleEndian(Space(4), value);
        return this;
    }

    public WireWriter Bytes(ReadOnlySpan<byte> value)
    {
        value.CopyTo(Space(value.Length));
        return this;
    }

    /// <summary>A u8 length and the UTF-8 bytes; a string of more than 255 bytes is refused (Str8Fits says it first).</summary>
    public WireWriter Str8(string value)
    {
        int count = Encoding.UTF8.GetByteCount(value);
        if (count > 255)
        {
            throw new ArgumentException($"A str8 holds 255 bytes; this one is {count}.", nameof(value));
        }

        U8((byte)count);
        Encoding.UTF8.GetBytes(value, Space(count));
        return this;
    }

    public static bool Str8Fits(string value) => Encoding.UTF8.GetByteCount(value) <= 255;

    private Span<byte> Space(int count)
    {
        if (_length + count > _bytes.Length)
        {
            Array.Resize(ref _bytes, Math.Max(_bytes.Length * 2, _length + count));
        }

        Span<byte> span = _bytes.AsSpan(_length, count);
        _length += count;
        return span;
    }
}
