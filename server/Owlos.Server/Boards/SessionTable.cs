using System.Collections.Concurrent;

namespace Owlos.Server.Boards;

/// <summary>The sessions now: by their number (the packets' header names it) and by controller (one session each).</summary>
public sealed class SessionTable
{
    private readonly ConcurrentDictionary<ushort, BoardSession> _byNumber = new();
    private readonly ConcurrentDictionary<Guid, BoardSession> _byThing = new();
    private readonly object _lock = new();
    private ushort _next = (ushort)Random.Shared.Next(1, ushort.MaxValue);

    public int Count => _byNumber.Count;

    public BoardSession? ByNumber(ushort number) => _byNumber.TryGetValue(number, out BoardSession? s) ? s : null;

    public BoardSession? ByThing(Guid thingId) => _byThing.TryGetValue(thingId, out BoardSession? s) ? s : null;

    public IReadOnlyList<BoardSession> All => _byNumber.Values.ToList();

    /// <summary>A number no session has, never 0.</summary>
    public ushort NewNumber()
    {
        lock (_lock)
        {
            for (int tries = 0; tries < ushort.MaxValue; tries++)
            {
                _next = _next == ushort.MaxValue ? (ushort)1 : (ushort)(_next + 1);
                if (!_byNumber.ContainsKey(_next))
                {
                    return _next;
                }
            }

            throw new InvalidOperationException("no session number is free");
        }
    }

    /// <summary>The controller's session from now on; the one it had before, if any, is given back (to be stopped).</summary>
    public BoardSession? Put(BoardSession s)
    {
        lock (_lock)
        {
            BoardSession? old = _byThing.TryGetValue(s.ThingId, out BoardSession? o) ? o : null;
            if (old is not null)
            {
                _byNumber.TryRemove(old.Number, out _);
            }

            _byNumber[s.Number] = s;
            _byThing[s.ThingId] = s;
            return old;
        }
    }

    /// <summary>The session is gone (only if it is still the one there).</summary>
    public void Remove(BoardSession s)
    {
        lock (_lock)
        {
            if (_byNumber.TryGetValue(s.Number, out BoardSession? there) && ReferenceEquals(there, s))
            {
                _byNumber.TryRemove(s.Number, out _);
            }

            if (_byThing.TryGetValue(s.ThingId, out BoardSession? mine) && ReferenceEquals(mine, s))
            {
                _byThing.TryRemove(s.ThingId, out _);
            }
        }
    }
}
