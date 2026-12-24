using System.Net;

namespace Owlos.Server.Boards;

/// <summary>
/// Packets per address per second and HELLOs per address per minute, in
/// memory (docs/ARCHITECTURE.md 9): past the limit an address's packets are
/// dropped until the next second or minute. Nothing is blocked and nothing is
/// kept - a controller's mistake costs it a moment, never its address.
/// </summary>
public sealed class AddressMeter
{
    private readonly object _lock = new();
    private readonly Dictionary<IPAddress, (long Second, int Count)> _packets = new();
    private readonly Dictionary<IPAddress, (long Minute, int Count)> _hellos = new();
    private readonly int _packetsPerSecond;
    private readonly int _hellosPerMinute;

    public AddressMeter(int packetsPerSecond, int hellosPerMinute)
    {
        _packetsPerSecond = packetsPerSecond;
        _hellosPerMinute = hellosPerMinute;
    }

    /// <summary>Counts a packet; false when the address has sent its share of this second.</summary>
    public bool Packet(IPAddress address, DateTimeOffset now)
    {
        long second = now.ToUnixTimeSeconds();
        lock (_lock)
        {
            (long Second, int Count) c = _packets.GetValueOrDefault(address);
            c = c.Second == second ? (second, c.Count + 1) : (second, 1);
            _packets[address] = c;
            return c.Count <= _packetsPerSecond;
        }
    }

    /// <summary>Counts a HELLO; false when the address has sent its share of this minute.</summary>
    public bool Hello(IPAddress address, DateTimeOffset now)
    {
        long minute = now.ToUnixTimeSeconds() / 60;
        lock (_lock)
        {
            (long Minute, int Count) c = _hellos.GetValueOrDefault(address);
            c = c.Minute == minute ? (minute, c.Count + 1) : (minute, 1);
            _hellos[address] = c;
            return c.Count <= _hellosPerMinute;
        }
    }

    /// <summary>The counts of seconds and minutes gone are forgotten.</summary>
    public void Sweep(DateTimeOffset now)
    {
        long second = now.ToUnixTimeSeconds();
        lock (_lock)
        {
            foreach (IPAddress a in _packets.Where(p => p.Value.Second < second).Select(p => p.Key).ToList())
            {
                _packets.Remove(a);
            }

            foreach (IPAddress a in _hellos.Where(p => p.Value.Minute < second / 60).Select(p => p.Key).ToList())
            {
                _hellos.Remove(a);
            }
        }
    }
}
