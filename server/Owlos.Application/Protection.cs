using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>A list of addresses and networks from the settings: "127.0.0.1, ::1, 10.0.0.0/8".</summary>
public sealed class AddressList
{
    private readonly IPNetwork[] _nets;

    public AddressList(string? list)
    {
        List<IPNetwork> nets = new List<IPNetwork>();
        foreach (string? item in (list ?? "").Split(',', ';', ' ').Select(x => x.Trim()).Where(x => x.Length > 0))
        {
            if (IPNetwork.TryParse(item, out IPNetwork net))
            {
                nets.Add(net);
            }
            else if (IPAddress.TryParse(item, out IPAddress? ip))
            {
                nets.Add(new IPNetwork(ip, ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128));
            }
            else
            {
                throw new FormatException($"'{item}' is not an address or a network (a.b.c.d, a.b.c.d/n, an IPv6 address).");
            }
        }

        _nets = nets.ToArray();
    }

    public bool IsEmpty => _nets.Length == 0;

    public bool Contains(IPAddress? ip)
    {
        if (ip is null)
        {
            return false;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        foreach (IPNetwork n in _nets)
        {
            if (n.BaseAddress.AddressFamily == ip.AddressFamily && n.Contains(ip))
            {
                return true;
            }
        }

        return false;
    }

    public bool Contains(string address) => IPAddress.TryParse(address, out IPAddress? ip) && Contains(ip);

    public override string ToString() => _nets.Length == 0 ? "(none)" : string.Join(", ", _nets);
}

/// <summary>The bad signs the guard counts, and how much each weighs.</summary>
public static class Sign
{
    public const string WrongPassword = "wrong_password";   // also a wrong TOTP, a locked account tried
    public const string RateLimited = "rate_limited";
    public const string Malformed = "malformed";
    public const string NotFound = "not_found";
    public const string TooBig = "too_big";
    public const string BadOrigin = "bad_origin";
    public const string Probe = "probe";                    // a scanner's path (/.env, /wp-login.php ...)
    public const string ScannerAgent = "scanner_agent";     // sqlmap, nikto ... in the User-Agent

    public static int Weight(string sign) => sign switch
    {
        Probe => 7,                                         // three probes and the address is blocked
        ScannerAgent => 5,
        WrongPassword => 3,
        RateLimited => 2,
        Malformed => 2,
        TooBig => 4,
        BadOrigin => 3,
        _ => 1,                                             // a 404 is a point; a flood of them a block
    };
}

/// <summary>
/// The IP guard (README.md 3): every bad sign is points against an address -
/// an IPv6 one's whole /64, which one home or phone has (Accounts.Network);
/// too many in the window and the address is blocked - 15 minutes, then an
/// hour, then a day. The blocks are kept in the database (IBans), so a
/// restart forgives nobody, and cached in memory, so asking costs nothing.
/// An address on the allow-list is never counted and never blocked.
/// </summary>
public sealed class IpGuard
{
    private readonly IBans _bans;
    private readonly IClock _clock;
    private readonly GuardOptions _options;
    private readonly AddressList _allow;
    private readonly ILogger<IpGuard> _log;

    public IpGuard(IBans bans, IClock clock, IOptions<GuardOptions> options, ILogger<IpGuard> log)
    {
        _bans = bans;
        _clock = clock;
        _options = options.Value;
        _allow = options.Value.AllowList();
        _log = log;
    }

    private sealed class Counter
    {
        public readonly Queue<(DateTimeOffset At, int Points)> Marks = new();
        public readonly Dictionary<string, int> Signs = [];
        public int Sum;
        public DateTimeOffset Last;
    }

    private readonly ConcurrentDictionary<string, Counter> _counters = new();
    private readonly ConcurrentDictionary<string, (Guid Id, DateTimeOffset Until)> _blocked = new();

    /// <summary>
    /// One counted bad sign, for the admin's page: what was asked and by what.
    /// In memory only, the last RecentKept of them - an attack's shape, not an
    /// archive (no bodies, no cookies, nothing of a person's).
    /// </summary>
    public sealed record Event(DateTimeOffset At, string Address, string Sign, int Points, string? Where, string? Agent);

    public const int RecentKept = 500;
    private readonly ConcurrentQueue<Event> _recent = new();

    public GuardOptions Options => _options;
    public AddressList Allow => _allow;

    /// <summary>At start: the blocks the database still holds (one kept for a single IPv6 address before blocks were by network holds its /64).</summary>
    public async Task Load()
    {
        foreach (Ban b in await _bans.Active(_clock.UtcNow, BanKind.Ip))
        {
            _blocked[Accounts.Network(b.Target)] = (b.Id, b.Until ?? DateTimeOffset.MaxValue);
        }
    }

    public bool IsBlocked(string address, out DateTimeOffset until)
    {
        until = default;
        string key = Accounts.Network(address);
        if (!_blocked.TryGetValue(key, out (Guid Id, DateTimeOffset Until) b))
        {
            return false;
        }

        if (b.Until <= _clock.UtcNow)
        {
            _blocked.TryRemove(key, out _);
            return false;
        }

        until = b.Until;
        return true;
    }

    /// <summary>A bad sign from an address; the block, when this one made it.</summary>
    public async Task<Ban?> Point(string address, string sign, int? weight = null, string? where = null, string? agent = null)
    {
        if (address.Length == 0 || _allow.Contains(address) || IsBlocked(address, out _))
        {
            return null;
        }

        string key = Accounts.Network(address);
        DateTimeOffset now = _clock.UtcNow;
        int points = weight ?? Sign.Weight(sign);
        _recent.Enqueue(new Event(now, address, sign, points, Cut(where, 160), Cut(agent, 160)));
        while (_recent.Count > RecentKept)
        {
            _recent.TryDequeue(out _);
        }

        Counter c = _counters.GetOrAdd(key, _ => new Counter());
        string reason;
        lock (c)
        {
            while (c.Marks.Count > 0 && now - c.Marks.Peek().At > _options.Window)
            {
                c.Sum -= c.Marks.Dequeue().Points;
            }

            c.Marks.Enqueue((now, points));
            c.Sum += points;
            c.Signs[sign] = c.Signs.GetValueOrDefault(sign) + 1;
            c.Last = now;
            if (c.Sum < _options.Points)
            {
                return null;
            }

            reason = string.Join(", ", c.Signs.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} x{kv.Value}"));
            c.Marks.Clear();
            c.Signs.Clear();
            c.Sum = 0;
        }

        // Blocked at once, for the shortest step: the database read below must not let more requests through.
        _blocked[key] = (Guid.Empty, now + _options.Steps[0]);
        try
        {
            return await Keep(key, reason, now);
        }
        catch (Exception e)
        {
            // Nobody waits for a point (Shield.Point): a fault here would be lost without this line.
            _log.LogError(e, "guard: block of {Address} kept in memory only", key);
            return null;
        }
    }

    /// <summary>The block a point made, for its step, kept in the database.</summary>
    private async Task<Ban> Keep(string address, string reason, DateTimeOffset now)
    {
        int before;
        try
        {
            before = await _bans.CountSince(BanKind.Ip, address, now - _options.Memory);
        }
        catch (Exception e)
        {
            _log.LogWarning("guard: cannot read earlier blocks of {Address}: {Problem}", address, e.Message);
            before = 0;
        }

        TimeSpan[] steps = _options.Steps;
        int level = before + 1;
        Ban ban = new Ban(Guid.CreateVersion7(now), BanKind.Ip, address, reason, level, now,
                          now + steps[Math.Min(level, steps.Length) - 1], null);
        _blocked[address] = (ban.Id, ban.Until!.Value);   // in memory first: the block holds even if the database hiccups
        try
        {
            await _bans.Add(ban);
        }
        catch (Exception e)
        {
            _log.LogWarning("guard: block of {Address} kept in memory only: {Problem}", address, e.Message);
        }

        _log.LogWarning("guard: {Address} blocked until {Until:u} (level {Level}: {Reason})", address, ban.Until, level, ban.Reason);
        return ban;
    }

    public Task<IReadOnlyList<Ban>> Active() => _bans.Active(_clock.UtcNow);

    /// <summary>The last counted signs, newest first.</summary>
    public IReadOnlyList<Event> Recent(int limit = 100) => _recent.Reverse().Take(limit).ToList();

    /// <summary>
    /// An admin blocks an address by hand: for a while, or until lifted
    /// (null). Level 0 marks it as by hand; it still makes the guard's next
    /// block of that address longer.
    /// </summary>
    public async Task<Ban> Block(string address, TimeSpan? span, string reason)
    {
        DateTimeOffset now = _clock.UtcNow;
        string key = Accounts.Network(address);
        Ban ban = new Ban(Guid.CreateVersion7(now), BanKind.Ip, key, reason, 0, now, span is { } s ? now + s : null, null);
        await _bans.Add(ban);
        _blocked[key] = (ban.Id, ban.Until ?? DateTimeOffset.MaxValue);
        _log.LogWarning("guard: {Address} blocked by hand until {Until}", key, ban.Until?.ToString("u") ?? "lifted");
        return ban;
    }

    private static string? Cut(string? s, int max) => s is null || s.Length <= max ? s : s[..max];

    /// <summary>An admin lifts a block: the database and the cache both forget it.</summary>
    public async Task<Ban?> Lift(Guid id)
    {
        Ban? b = await _bans.Lift(id, _clock.UtcNow);
        if (b is not null && b.Kind == BanKind.Ip)
        {
            string key = Accounts.Network(b.Target);
            _blocked.TryRemove(key, out _);
            _counters.TryRemove(key, out _);
        }

        return b;
    }

    public sealed record CounterView(string Address, int Points, DateTimeOffset Last, IReadOnlyDictionary<string, int> Signs);

    /// <summary>The counters now - for the admin's protection page.</summary>
    public IReadOnlyList<CounterView> Counters()
    {
        DateTimeOffset now = _clock.UtcNow;
        List<CounterView> list = new List<CounterView>();
        foreach ((string addr, Counter c) in _counters)
        {
            lock (c)
            {
                if (now - c.Last <= _options.Window && c.Sum > 0)
                {
                    list.Add(new CounterView(addr, c.Sum, c.Last, new Dictionary<string, int>(c.Signs)));
                }
            }
        }

        return list.OrderByDescending(x => x.Points).ToList();
    }

    /// <summary>Old counters and ended blocks out of memory (Maintenance calls it).</summary>
    public void Sweep()
    {
        DateTimeOffset now = _clock.UtcNow;
        foreach ((string addr, Counter c) in _counters)
        {
            lock (c)
            {
                if (now - c.Last > _options.Window)
                {
                    _counters.TryRemove(addr, out _);
                }
            }
        }

        foreach ((string addr, (Guid Id, DateTimeOffset Until) b) in _blocked)
        {
            if (b.Until <= now)
            {
                _blocked.TryRemove(addr, out _);
            }
        }
    }
}
