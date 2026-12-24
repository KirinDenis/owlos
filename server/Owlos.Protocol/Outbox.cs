namespace Owlos.Protocol;

/// <summary>
/// The one message of a side that waits for its ACK (docs/PROTOCOL.md 7): the
/// caller seals and sends it, and says so with Sent; DueAgain says when to send
/// it again (each time a new packet with RETRY), Lost when its four sends are
/// spent. An ACK of any of its sends ends the wait.
/// </summary>
public sealed class Outbox
{
    private readonly List<uint> _seqs = new List<uint>();
    private DateTimeOffset _due;

    /// <summary>The waiting message's type; null when nothing waits.</summary>
    public PacketType? Type { get; private set; }

    public byte[] Body { get; private set; } = Array.Empty<byte>();

    /// <summary>What the message was for, for the one who acts on its ACK (the wishes a SET sent, the transfer a START opened).</summary>
    public object? Note { get; private set; }

    public PacketFlags Flags { get; private set; }

    public bool Busy => Type is not null;

    public int Sends => _seqs.Count;

    public void Put(PacketType type, byte[] body, object? note = null, PacketFlags flags = PacketFlags.None)
    {
        if (Busy)
        {
            throw new InvalidOperationException("A message waits for its ACK already.");
        }

        Type = type;
        Body = body;
        Note = note;
        Flags = flags;
        _seqs.Clear();
    }

    /// <summary>A send of the message, with this seq, now.</summary>
    public void Sent(uint seq, DateTimeOffset now)
    {
        _seqs.Add(seq);
        _due = now + Packets.MessageWaits[Math.Min(_seqs.Count, Packets.MessageWaits.Length) - 1];
    }

    public bool DueAgain(DateTimeOffset now) => Busy && _seqs.Count > 0 && _seqs.Count < Packets.MessageWaits.Length && now >= _due;

    public bool Lost(DateTimeOffset now) => Busy && _seqs.Count >= Packets.MessageWaits.Length && now >= _due;

    /// <summary>When DueAgain or Lost next turns true; null when nothing waits.</summary>
    public DateTimeOffset? NextDue => Busy && _seqs.Count > 0 ? _due : null;

    /// <summary>True when this ACK answers one of the message's sends: the outbox is free again.</summary>
    public bool Acked(uint seq)
    {
        if (!Busy || !_seqs.Contains(seq))
        {
            return false;
        }

        Clear();
        return true;
    }

    public void Clear()
    {
        Type = null;
        Body = Array.Empty<byte>();
        Note = null;
        Flags = PacketFlags.None;
        _seqs.Clear();
    }
}
