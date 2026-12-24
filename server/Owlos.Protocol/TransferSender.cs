namespace Owlos.Protocol;

/// <summary>
/// The sending side of a transfer (docs/PROTOCOL.md 7), Go-Back-N as in
/// ViewOwl's server: up to Window chunks in flight; the receiver says the chunk
/// it expects next; a chunk with no ACK in ChunkWait is sent again from there,
/// and after ChunkSends sends the transfer has failed.
/// </summary>
public sealed class TransferSender
{
    private readonly DateTimeOffset[] _sentAt;
    private readonly int[] _timeouts;
    private int _base;
    private int _next;

    public TransferSender(byte transfer, TransferKind kind, byte device, byte[] bytes, int chunk)
    {
        if (bytes.Length == 0 || chunk < 1)
        {
            throw new ArgumentException("A transfer has bytes, in chunks of a byte at least.");
        }

        Transfer = transfer;
        Kind = kind;
        Device = device;
        Bytes = bytes;
        Chunk = chunk;
        Chunks = (bytes.Length + chunk - 1) / chunk;
        if (Chunks > ushort.MaxValue)
        {
            throw new ArgumentException($"{Chunks} chunks; a transfer has {ushort.MaxValue} at most.");
        }

        Crc = Crc32.Of(bytes);
        _sentAt = new DateTimeOffset[Chunks];
        _timeouts = new int[Chunks];
    }

    public byte Transfer { get; }

    public TransferKind Kind { get; }

    public byte Device { get; }

    public byte[] Bytes { get; }

    public int Chunk { get; }

    public int Chunks { get; }

    public uint Crc { get; }

    /// <summary>Chunks sent again, for the link's record.</summary>
    public int Retries { get; private set; }

    public bool Failed { get; private set; }

    /// <summary>Every chunk acknowledged: DONE is next.</summary>
    public bool AllIn => _base >= Chunks;

    public StartMessage Start() => new(Transfer, Kind, Device, (uint)Bytes.Length, Crc, (ushort)Chunk, (ushort)Chunks);

    /// <summary>The chunks to send now: again from the oldest one whose wait ran out, then new ones while the window has room.</summary>
    public IReadOnlyList<int> ToSend(DateTimeOffset now)
    {
        List<int> send = new List<int>();
        if (Failed || AllIn)
        {
            return send;
        }

        for (int i = _base; i < _next; i++)
        {
            if (now - _sentAt[i] >= Packets.ChunkWait)
            {
                // As in ViewOwl: the oldest chunk whose wait ran out counts a try, the ones after it are only sent again.
                _timeouts[i]++;
                if (_timeouts[i] >= Packets.ChunkSends)
                {
                    Failed = true;
                    return send;
                }

                Retries++;
                _next = i;
                break;
            }
        }

        while (_next < Chunks && _next < _base + Packets.Window)
        {
            send.Add(_next);
            _sentAt[_next] = now;
            _next++;
        }

        return send;
    }

    public DataMessage Data(int index)
    {
        int at = index * Chunk;
        int length = Math.Min(Chunk, Bytes.Length - at);
        return new DataMessage(Transfer, (ushort)index, Bytes.AsSpan(at, length).ToArray());
    }

    public bool IsLast(int index) => index == Chunks - 1;

    /// <summary>The receiver expects this chunk next: every one before it is in.</summary>
    public void Acked(int next)
    {
        if (next > _base && next <= Chunks)
        {
            _base = next;
            if (_next < _base)
            {
                _next = _base;
            }
        }
    }

    /// <summary>When the oldest chunk in flight runs out of wait; null when none is in flight.</summary>
    public DateTimeOffset? NextDue
    {
        get
        {
            if (Failed || _base >= _next)
            {
                return null;
            }

            DateTimeOffset due = DateTimeOffset.MaxValue;
            for (int i = _base; i < _next; i++)
            {
                DateTimeOffset at = _sentAt[i] + Packets.ChunkWait;
                if (at < due)
                {
                    due = at;
                }
            }

            return due;
        }
    }
}
