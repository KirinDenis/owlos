using System.Buffers.Binary;
using System.Text;

namespace Owlos.Protocol;

/// <summary>Reads a body; anything short or malformed is a ProtocolException, caught where the packet came in.</summary>
public sealed class WireReader
{
    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

    private readonly byte[] _bytes;
    private readonly int _end;
    private int _at;

    public WireReader(byte[] bytes)
        : this(bytes, 0, bytes.Length)
    {
    }

    public WireReader(byte[] bytes, int offset, int count)
    {
        _bytes = bytes;
        _at = offset;
        _end = offset + count;
    }

    public int Left => _end - _at;

    public bool AtEnd => _at == _end;

    public byte U8() => Take(1)[0];

    public sbyte I8() => (sbyte)Take(1)[0];

    public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public short I16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));

    public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public ulong U64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));

    public float F32() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

    public byte[] Bytes(int count) => Take(count).ToArray();

    /// <summary>Everything left.</summary>
    public byte[] Rest() => Take(Left).ToArray();

    public string Str8()
    {
        int count = U8();
        ReadOnlySpan<byte> bytes = Take(count);
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new ProtocolException("A string that is not UTF-8.");
        }
    }

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || _end - _at < count)
        {
            throw new ProtocolException($"The body ends {count - Left} bytes too soon.");
        }

        ReadOnlySpan<byte> span = _bytes.AsSpan(_at, count);
        _at += count;
        return span;
    }
}
