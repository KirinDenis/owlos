namespace Owlos.Protocol;

/// <summary>
/// The receiving side of a transfer (docs/PROTOCOL.md 7): it keeps only the
/// chunk it expects next, and every DATA is answered with the chunk expected
/// then. At the DONE, the CRC32 of all the bytes decides.
/// </summary>
public sealed class TransferReceiver
{
    private readonly byte[] _bytes;
    private int _next;
    private int _filled;

    public TransferReceiver(StartMessage start)
    {
        Start = start;
        _bytes = new byte[start.Size];
    }

    public StartMessage Start { get; }

    public ushort Next => (ushort)_next;

    public bool Complete => _next == Start.Chunks && _filled == _bytes.Length;

    /// <summary>A DATA: kept when it is the chunk expected next and of the right size; the chunk expected now, for the ACK.</summary>
    public ushort Take(DataMessage data)
    {
        if (data.Transfer != Start.Transfer || data.Index != _next || _next >= Start.Chunks)
        {
            return Next;
        }

        int at = _next * Start.Chunk;
        int length = Math.Min(Start.Chunk, _bytes.Length - at);
        if (data.Bytes.Length != length)
        {
            return Next;
        }

        data.Bytes.CopyTo(_bytes, at);
        _filled += length;
        _next++;
        return Next;
    }

    /// <summary>At the DONE: Kept with the bytes when all came and the CRC matches.</summary>
    public DoneResult Finish(out byte[] bytes)
    {
        bytes = _bytes;
        if (!Complete || Crc32.Of(_bytes) != Start.Crc)
        {
            return DoneResult.CrcMismatch;
        }

        return DoneResult.Kept;
    }
}
