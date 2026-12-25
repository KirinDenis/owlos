using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Tests;

// The ports in memory: the unit tests' fakes (the server itself always runs on
// PostgreSQL). Each keeps copies, never the caller's objects, so a use case
// that forgets to Update is caught by a test.

public sealed class MemoryUsers : IUsers
{
    private readonly Dictionary<Guid, User> _users = [];
    private readonly object _lock = new();

    private static User Copy(User u) => new(u.Id, u.EmailKey is { } k ? k.ToArray() : null, u.EmailVerified, u.Name, u.PasswordHash, u.Role, u.State,
                                            u.BlockReason, u.Created, u.LastSeen);

    public Task<User?> ById(Guid id)
    {
        lock (_lock)
        {
            return Task.FromResult(_users.TryGetValue(id, out User? u) ? Copy(u) : null);
        }
    }

    public Task<User?> ByEmailKey(byte[] key)
    {
        lock (_lock)
        {
            return Task.FromResult(_users.Values.FirstOrDefault(u => u.HasEmailKey(key)) is { } u ? Copy(u) : null);
        }
    }

    public Task<bool> Add(User user)
    {
        lock (_lock)
        {
            if (Taken(user))
            {
                return Task.FromResult(false);
            }

            _users[user.Id] = Copy(user);
            return Task.FromResult(true);
        }
    }

    public Task<bool> Update(User user)
    {
        lock (_lock)
        {
            if (Taken(user))
            {
                return Task.FromResult(false);
            }

            _users[user.Id] = Copy(user);
            return Task.FromResult(true);
        }
    }

    public Task MarkSeen(Guid id, DateTimeOffset at)
    {
        lock (_lock)
        {
            if (_users.TryGetValue(id, out User? u) && u.State != UserState.Deleted && (u.LastSeen is null || u.LastSeen < at))
            {
                _users[id] = new User(u.Id, u.EmailKey, u.EmailVerified, u.Name, u.PasswordHash, u.Role, u.State, u.BlockReason, u.Created, at);
            }

            return Task.CompletedTask;
        }
    }

    public Task<bool> ChangePasswordHash(Guid id, string was, string hash)
    {
        lock (_lock)
        {
            if (!_users.TryGetValue(id, out User? u) || u.PasswordHash != was)
            {
                return Task.FromResult(false);
            }

            _users[id] = new User(u.Id, u.EmailKey, u.EmailVerified, u.Name, hash, u.Role, u.State, u.BlockReason, u.Created, u.LastSeen);
            return Task.FromResult(true);
        }
    }

    private bool Taken(User user) => user.EmailKey is { } key && _users.Values.Any(u => u.Id != user.Id && u.HasEmailKey(key));

    public Task<IReadOnlyList<User>> Unverified(DateTimeOffset before, int limit)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<User>>(_users.Values.Where(u => u.State == UserState.Active && !u.EmailVerified && u.Created < before)
                .OrderBy(u => u.Created).Take(limit).Select(Copy).ToList());
        }
    }

    public Task<IReadOnlyList<User>> Search(UserQuery q, DateTimeOffset now)
    {
        lock (_lock)
        {
            IEnumerable<User> all = _users.Values.Where(u => u.State != UserState.Deleted);
            if (!string.IsNullOrWhiteSpace(q.Text))
            {
                string t = q.Text.Trim();
                all = all.Where(u => u.Name.Contains(t, StringComparison.OrdinalIgnoreCase));
            }

            if (q.EmailKey is { } key)
            {
                all = all.Where(u => u.HasEmailKey(key));
            }

            if (q.State is { } s)
            {
                all = all.Where(u => u.State == s);
            }

            if (q.Verified is { } v)
            {
                all = all.Where(u => u.EmailVerified == v);
            }

            if (q.ActiveDays is { } d)
            {
                all = all.Where(u => u.LastSeen >= now.AddDays(-d));
            }

            return Task.FromResult<IReadOnlyList<User>>(all.OrderByDescending(u => u.Created).Skip(q.Offset).Take(q.Limit).Select(Copy).ToList());
        }
    }

    public Task<UserStats> Stats(DateTimeOffset now)
    {
        lock (_lock)
        {
            List<User> live = _users.Values.Where(u => u.State != UserState.Deleted).ToList();
            int Active(int days) => live.Count(u => u.IsActive && u.LastSeen >= now.AddDays(-days));
            return Task.FromResult(new UserStats(live.Count, live.Count(u => u.EmailVerified), Active(1), Active(7), Active(30),
                live.Count(u => u.State == UserState.Blocked), live.Count(u => u.IsActive && u.Role == Role.Admin)));
        }
    }

    public Task RemoveIdentities(Guid userId) => Task.CompletedTask;

    /// <summary>For tests: how many accounts there are (deleted ones too).</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _users.Count;
            }
        }
    }
}

public sealed class MemorySessions : ISessions
{
    private readonly Dictionary<Guid, Session> _s = [];
    private readonly object _lock = new();

    public Task Add(Session s)
    {
        lock (_lock)
        {
            _s[s.Id] = s;
        }

        return Task.CompletedTask;
    }

    public Task<Session?> ByTokenHash(byte[] h)
    {
        lock (_lock)
        {
            return Task.FromResult(_s.Values.FirstOrDefault(s => s.TokenHash.AsSpan().SequenceEqual(h)));
        }
    }

    public Task<Session?> ById(Guid id)
    {
        lock (_lock)
        {
            return Task.FromResult(_s.GetValueOrDefault(id));
        }
    }

    public Task Update(Session s)
    {
        lock (_lock)
        {
            if (_s.ContainsKey(s.Id))
            {
                _s[s.Id] = s;
            }
        }

        return Task.CompletedTask;
    }

    public Task Remove(Guid id)
    {
        lock (_lock)
        {
            _s.Remove(id);
        }

        return Task.CompletedTask;
    }

    public Task<int> RemoveAllOf(Guid userId, Guid? except = null, SessionKind? kind = null)
    {
        lock (_lock)
        {
            List<Guid> ids = _s.Values.Where(s => s.UserId == userId && s.Id != except && (kind is null || s.Kind == kind)).Select(s => s.Id).ToList();
            foreach (Guid id in ids)
            {
                _s.Remove(id);
            }

            return Task.FromResult(ids.Count);
        }
    }

    public Task<IReadOnlyList<Session>> ListOf(Guid userId)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<Session>>(_s.Values.Where(s => s.UserId == userId).OrderByDescending(s => s.LastUsed).ToList());
        }
    }

    public Task<IReadOnlyList<Session>> LiveOfKind(SessionKind kind, DateTimeOffset now)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<Session>>(_s.Values.Where(s => s.Kind == kind && s.IsAlive(now)).OrderByDescending(s => s.LastUsed).ToList());
        }
    }

    public Task<int> RemoveExpired(DateTimeOffset now)
    {
        lock (_lock)
        {
            List<Guid> ids = _s.Values.Where(s => !s.IsAlive(now)).Select(s => s.Id).ToList();
            foreach (Guid id in ids)
            {
                _s.Remove(id);
            }

            return Task.FromResult(ids.Count);
        }
    }
}

public sealed class MemoryTokens : ITokens
{
    private readonly List<OneTimeToken> _t = [];
    private readonly object _lock = new();

    public Task Add(OneTimeToken t)
    {
        lock (_lock)
        {
            _t.Add(t);
        }

        return Task.CompletedTask;
    }

    private OneTimeToken? Live(byte[] hash, IReadOnlyCollection<TokenPurpose> purposes, DateTimeOffset now) =>
        _t.FirstOrDefault(t => t.Hash.AsSpan().SequenceEqual(hash) && purposes.Contains(t.Purpose) && now < t.Expires);

    public Task<OneTimeToken?> Find(byte[] hash, IReadOnlyCollection<TokenPurpose> purposes, DateTimeOffset now)
    {
        lock (_lock)
        {
            return Task.FromResult(Live(hash, purposes, now));
        }
    }

    public Task<OneTimeToken?> Take(byte[] hash, IReadOnlyCollection<TokenPurpose> purposes, DateTimeOffset now)
    {
        lock (_lock)
        {
            OneTimeToken? t = Live(hash, purposes, now);
            if (t is not null)
            {
                _t.Remove(t);
            }

            return Task.FromResult(t);
        }
    }

    public Task RemoveAllOf(Guid userId, TokenPurpose? purpose = null)
    {
        lock (_lock)
        {
            _t.RemoveAll(t => t.UserId == userId && (purpose is null || t.Purpose == purpose));
        }

        return Task.CompletedTask;
    }

    public Task<int> RemoveExpired(DateTimeOffset now)
    {
        lock (_lock)
        {
            return Task.FromResult(_t.RemoveAll(t => t.Expires <= now));
        }
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _t.Count;
            }
        }
    }
}

public sealed class MemoryBans : IBans
{
    private readonly List<Ban> _b = [];
    private readonly object _lock = new();

    public Task Add(Ban ban)
    {
        lock (_lock)
        {
            _b.Add(ban);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Ban>> Active(DateTimeOffset now, BanKind? kind = null)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<Ban>>(_b.Where(b => b.IsActive(now) && (kind is null || b.Kind == kind)).OrderByDescending(b => b.Created).ToList());
        }
    }

    public Task<int> RemoveEnded(DateTimeOffset cut, DateTimeOffset now)
    {
        lock (_lock)
        {
            return Task.FromResult(_b.RemoveAll(b => b.Created < cut && (b.Lifted is not null || (b.Until is { } u && u <= now))));
        }
    }

    public Task<int> CountSince(BanKind kind, string target, DateTimeOffset since)
    {
        lock (_lock)
        {
            return Task.FromResult(_b.Count(b => b.Kind == kind && b.Target == target && b.Created >= since));
        }
    }

    public Task<Ban?> Lift(Guid id, DateTimeOffset now)
    {
        lock (_lock)
        {
            int i = _b.FindIndex(b => b.Id == id && b.Lifted is null);
            if (i < 0)
            {
                return Task.FromResult<Ban?>(null);
            }

            _b[i] = _b[i] with { Lifted = now };
            return Task.FromResult<Ban?>(_b[i]);
        }
    }

    public Task<int> LiftAllOf(BanKind kind, string target, DateTimeOffset now)
    {
        lock (_lock)
        {
            int n = 0;
            for (int i = 0; i < _b.Count; i++)
            {
                if (_b[i].Kind == kind && _b[i].Target == target && _b[i].Lifted is null)
                {
                    _b[i] = _b[i] with { Lifted = now };
                    n++;
                }
            }

            return Task.FromResult(n);
        }
    }
}

public sealed class MemoryActivity : IActivity
{
    private readonly List<ActivityEvent> _e = [];
    private readonly object _lock = new();
    private long _ids;

    public Task Add(ActivityEvent e)
    {
        lock (_lock)
        {
            _e.Add(e with { Id = ++_ids });
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ActivityEvent>> ListOf(Guid userId, int limit)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<ActivityEvent>>(_e.Where(e => e.UserId == userId).OrderByDescending(e => e.Id).Take(limit).ToList());
        }
    }

    public Task Anonymise(Guid userId)
    {
        lock (_lock)
        {
            for (int i = 0; i < _e.Count; i++)
            {
                if (_e[i].UserId == userId)
                {
                    _e[i] = _e[i] with { UserId = null, Address = null, Detail = null };
                }
            }
        }

        return Task.CompletedTask;
    }

    public Task<int> RemoveBefore(DateTimeOffset cut)
    {
        lock (_lock)
        {
            return Task.FromResult(_e.RemoveAll(e => e.At < cut));
        }
    }

    public Task<int> EraseAddressesBefore(DateTimeOffset cut)
    {
        lock (_lock)
        {
            int n = 0;
            for (int i = 0; i < _e.Count; i++)
            {
                if (_e[i].Address is not null && _e[i].At < cut)
                {
                    _e[i] = _e[i] with { Address = null };
                    n++;
                }
            }

            return Task.FromResult(n);
        }
    }

    public Task<IReadOnlyList<DayCount>> PerDay(string kind, DateTimeOffset since)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<DayCount>>(_e.Where(e => e.Kind == kind && e.At >= since)
                .GroupBy(e => DateOnly.FromDateTime(e.At.UtcDateTime)).OrderBy(g => g.Key).Select(g => new DayCount(g.Key, g.Count())).ToList());
        }
    }

    public Task<IReadOnlyList<ActivityEvent>> AdminSignIns(int limit)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<ActivityEvent>>(_e.Where(e => e.Kind == Activity.AdminLogin || (e.Kind == Activity.LoginFailed && e.Detail is "admin" or "totp"))
                .OrderByDescending(e => e.Id).Take(limit).ToList());
        }
    }

    /// <summary>For tests: every event, oldest first.</summary>
    public IReadOnlyList<ActivityEvent> All
    {
        get
        {
            lock (_lock)
            {
                return _e.ToList();
            }
        }
    }
}

public sealed class MemoryAdminSecrets : IAdminSecrets
{
    private readonly Dictionary<Guid, (byte[] Secret, long LastStep)> _s = [];
    private readonly object _lock = new();

    public Task<(byte[] Secret, long LastStep)?> Get(Guid userId)
    {
        lock (_lock)
        {
            return Task.FromResult<(byte[] Secret, long LastStep)?>(_s.TryGetValue(userId, out (byte[] Secret, long LastStep) v) ? v : null);
        }
    }

    public Task Set(Guid userId, byte[] secret, DateTimeOffset now)
    {
        lock (_lock)
        {
            _s[userId] = (secret, 0);
        }

        return Task.CompletedTask;
    }

    public Task<bool> Use(Guid userId, long step)
    {
        lock (_lock)
        {
            if (!_s.TryGetValue(userId, out (byte[] Secret, long LastStep) v) || v.LastStep >= step)
            {
                return Task.FromResult(false);
            }

            _s[userId] = (v.Secret, step);
            return Task.FromResult(true);
        }
    }

    public Task Remove(Guid userId)
    {
        lock (_lock)
        {
            _s.Remove(userId);
        }

        return Task.CompletedTask;
    }
}

/// <summary>The mail in memory, for tests.</summary>
public sealed class MemoryMailer : IMailer
{
    private readonly List<Mail> _sent = [];

    public Task Send(Mail mail)
    {
        lock (_sent)
        {
            _sent.Add(mail);
        }

        return Task.CompletedTask;
    }

    public IReadOnlyList<Mail> Sent
    {
        get
        {
            lock (_sent)
            {
                return _sent.ToList();
            }
        }
    }
}

public sealed class MemoryLoginLocks : ILoginLocks
{
    private readonly Dictionary<string, (int Fails, DateTimeOffset Since, DateTimeOffset? Until)> _l = [];
    private readonly object _lock = new();

    public Task<DateTimeOffset?> LockedUntil(string key, DateTimeOffset now)
    {
        lock (_lock)
        {
            return Task.FromResult(_l.TryGetValue(key, out (int Fails, DateTimeOffset Since, DateTimeOffset? Until) v) && v.Until > now ? v.Until : null);
        }
    }

    public Task<int> AddFail(string key, DateTimeOffset now, TimeSpan window)
    {
        lock (_lock)
        {
            (int, DateTimeOffset, DateTimeOffset? Until) v = _l.TryGetValue(key, out (int Fails, DateTimeOffset Since, DateTimeOffset? Until) t) && now - t.Since <= window ? (t.Fails + 1, t.Since, t.Until) : (1, now, t.Until);
            _l[key] = v;
            return Task.FromResult(v.Item1);
        }
    }

    public Task Lock(string key, DateTimeOffset now, DateTimeOffset until)
    {
        lock (_lock)
        {
            _l[key] = (0, now, until);
        }

        return Task.CompletedTask;
    }

    public Task Remove(string key)
    {
        lock (_lock)
        {
            _l.Remove(key);
        }

        return Task.CompletedTask;
    }

    public Task<int> RemoveOld(DateTimeOffset now, TimeSpan window)
    {
        lock (_lock)
        {
            List<string> old = _l.Where(kv => (kv.Value.Until is null || kv.Value.Until <= now) && now - kv.Value.Since > window).Select(kv => kv.Key).ToList();
            foreach (string? k in old)
            {
                _l.Remove(k);
            }

            return Task.FromResult(old.Count);
        }
    }
}

/// <summary>Memory always answers.</summary>
public sealed class MemoryStoreHealth : IStoreHealth
{
    public Task<string?> Problem() => Task.FromResult<string?>(null);
}

public sealed class MemoryThings : IThings
{
    private readonly Dictionary<Guid, Thing> _things = [];
    private readonly Dictionary<(Guid, string, string), ThingProperty> _properties = [];
    private readonly object _lock = new();

    private static Thing Copy(Thing t) => Thing.Restore(t);

    private static ThingProperty Copy(ThingProperty p) =>
        new(p.ThingId, p.Driver, p.Name, p.Type, p.Access, p.Unit, p.Value, p.ReportedAt, p.Desired, p.DesiredAt, p.ReadingAt);

    public Task Add(Thing thing)
    {
        lock (_lock)
        {
            _things[thing.Id] = Copy(thing);
        }

        return Task.CompletedTask;
    }

    public Task<Thing?> ById(Guid id)
    {
        lock (_lock)
        {
            return Task.FromResult(_things.TryGetValue(id, out Thing? t) ? Copy(t) : null);
        }
    }

    public Task<Thing?> ByTokenHash(byte[] tokenHash)
    {
        lock (_lock)
        {
            return Task.FromResult(_things.Values.FirstOrDefault(t => t.TokenHash.AsSpan().SequenceEqual(tokenHash)) is { } t ? Copy(t) : null);
        }
    }

    public Task<IReadOnlyList<Thing>> ListOf(Guid ownerId)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<Thing>>(_things.Values.Where(t => t.OwnerId == ownerId).OrderBy(t => t.Name).Select(Copy).ToList());
        }
    }

    public Task<int> CountOf(Guid ownerId)
    {
        lock (_lock)
        {
            return Task.FromResult(_things.Values.Count(t => t.OwnerId == ownerId));
        }
    }

    public Task Update(Thing thing)
    {
        lock (_lock)
        {
            // As the database's one statement does: the person's columns only.
            if (_things.TryGetValue(thing.Id, out Thing? stored))
            {
                stored.Rename(thing.Name);
                stored.ChooseChip(thing.Chip);
                stored.Rewire(thing.Wiring.ToList(), thing.WiringCrc);
            }
        }

        return Task.CompletedTask;
    }

    public Task Rekey(Thing thing)
    {
        lock (_lock)
        {
            if (_things.TryGetValue(thing.Id, out Thing? stored))
            {
                stored.ReplaceToken(thing.TokenHash.ToArray(), thing.KeyBox!.ToArray());
            }
        }

        return Task.CompletedTask;
    }

    public Task SaveBoardSide(Thing thing)
    {
        lock (_lock)
        {
            if (_things.TryGetValue(thing.Id, out Thing? stored))
            {
                DateTimeOffset? seen = stored.LastSeen is { } a && thing.LastSeen is { } b ? (a > b ? a : b) : stored.LastSeen ?? thing.LastSeen;
                if (seen is { } at)
                {
                    stored.Reported(thing.Board, thing.Firmware, at);
                }

                stored.Declare(thing.Declared.ToArray(), thing.DeclaredCrc);
                stored.Runs(thing.BoardWiringCrc);
            }
        }

        return Task.CompletedTask;
    }

    public Task SaveHello(Thing thing)
    {
        lock (_lock)
        {
            if (_things.TryGetValue(thing.Id, out Thing? stored))
            {
                stored.Introduced(thing.Chip, thing.Firmware, thing.Board, thing.Mac, thing.LastReset, thing.Signer, thing.LastSeen!.Value);
                stored.TakeHello(thing.HelloBoot, thing.HelloCount);
                stored.Runs(thing.BoardWiringCrc);
            }
        }

        return Task.CompletedTask;
    }

    public Task SaveLeft(Guid thingId, DateTimeOffset at)
    {
        lock (_lock)
        {
            if (_things.TryGetValue(thingId, out Thing? stored))
            {
                stored.Left(at);
            }
        }

        return Task.CompletedTask;
    }

    public Task RemoveProperties(Guid thingId, IReadOnlyList<ThingProperty> gone)
    {
        lock (_lock)
        {
            foreach (ThingProperty p in gone)
            {
                _properties.Remove((thingId, p.Driver, p.Name));
            }
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ThingProperty>> PropertiesOf(Guid ownerId)
    {
        lock (_lock)
        {
            HashSet<Guid> mine = _things.Values.Where(t => t.OwnerId == ownerId).Select(t => t.Id).ToHashSet();
            return Task.FromResult<IReadOnlyList<ThingProperty>>(_properties.Values.Where(p => mine.Contains(p.ThingId)).Select(Copy).ToList());
        }
    }

    public Task Remove(Guid id)
    {
        lock (_lock)
        {
            RemoveLocked(id);
        }

        return Task.CompletedTask;
    }

    public Task<int> RemoveAllOf(Guid ownerId)
    {
        lock (_lock)
        {
            List<Guid> ids = _things.Values.Where(t => t.OwnerId == ownerId).Select(t => t.Id).ToList();
            foreach (Guid id in ids)
            {
                RemoveLocked(id);
            }

            return Task.FromResult(ids.Count);
        }
    }

    // As the database's foreign keys do: a thing gone takes its properties with it.
    private void RemoveLocked(Guid id)
    {
        _things.Remove(id);
        foreach ((Guid, string, string) key in _properties.Keys.Where(k => k.Item1 == id).ToList())
        {
            _properties.Remove(key);
        }
    }

    public Task<IReadOnlyList<ThingProperty>> Properties(Guid thingId)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<ThingProperty>>(_properties.Values.Where(p => p.ThingId == thingId)
                .OrderBy(p => p.Driver, StringComparer.Ordinal).ThenBy(p => p.Name, StringComparer.Ordinal).Select(Copy).ToList());
        }
    }

    public Task<ThingProperty?> Property(Guid thingId, string driver, string name)
    {
        lock (_lock)
        {
            return Task.FromResult(_properties.TryGetValue((thingId, driver, name), out ThingProperty? p) ? Copy(p) : null);
        }
    }

    /// <summary>For the tests: what happens between a report's read of the properties and its write (a person's wish, say).</summary>
    public Func<Task>? WhileReporting { get; set; }

    /// <summary>As the database: of a known property only the columns a report sets; the wish stays as it is kept.</summary>
    public async Task SaveReported(Guid thingId, IReadOnlyList<ThingProperty> properties)
    {
        if (WhileReporting is { } meanwhile)
        {
            WhileReporting = null;
            await meanwhile();
        }

        lock (_lock)
        {
            if (!_things.ContainsKey(thingId))
            {
                throw new InvalidOperationException("no such thing: the database's foreign key would refuse these properties");
            }

            foreach (ThingProperty p in properties)
            {
                (Guid, string, string) key = (p.ThingId, p.Driver, p.Name);
                _properties[key] = _properties.TryGetValue(key, out ThingProperty? kept)
                    ? new ThingProperty(p.ThingId, p.Driver, p.Name, p.Type, p.Access, p.Unit, p.Value, p.ReportedAt, kept.Desired, kept.DesiredAt, p.ReadingAt)
                    : Copy(p);
            }
        }
    }

    public Task Desire(Guid thingId, string driver, string name, string desired, DateTimeOffset at)
    {
        lock (_lock)
        {
            if (_properties.TryGetValue((thingId, driver, name), out ThingProperty? p))
            {
                _properties[(thingId, driver, name)] = new ThingProperty(p.ThingId, p.Driver, p.Name, p.Type, p.Access, p.Unit, p.Value, p.ReportedAt,
                                                                         desired, at, p.ReadingAt);
            }
        }

        return Task.CompletedTask;
    }

    public Task WishDone(Guid thingId, string driver, string name, DateTimeOffset madeAt)
    {
        lock (_lock)
        {
            if (_properties.TryGetValue((thingId, driver, name), out ThingProperty? p) && p.DesiredAt == madeAt)
            {
                _properties[(thingId, driver, name)] = new ThingProperty(p.ThingId, p.Driver, p.Name, p.Type, p.Access, p.Unit, p.Value, p.ReportedAt,
                                                                         null, null, p.ReadingAt);
            }
        }

        return Task.CompletedTask;
    }

    public Task<ThingStats> Stats(DateTimeOffset now, TimeSpan online)
    {
        lock (_lock)
        {
            return Task.FromResult(new ThingStats(_things.Count, _things.Values.Count(t => t.IsOnline(now, online)), _properties.Count));
        }
    }
}

public sealed class MemoryReadings : IReadings
{
    private readonly List<Reading> _r = [];
    private readonly object _lock = new();
    private long _ids;

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _r.Count;
            }
        }
    }

    public Task Add(IReadOnlyList<Reading> readings)
    {
        lock (_lock)
        {
            foreach (Reading r in readings)
            {
                _r.Add(r with { Id = ++_ids });
            }
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Reading>> Since(Guid thingId, string driver, string name, DateTimeOffset since, int limit)
    {
        lock (_lock)
        {
            List<Reading> newest = _r.Where(r => r.ThingId == thingId && r.Driver == driver && r.Name == name && r.At >= since)
                .OrderByDescending(r => r.At).Take(limit).ToList();
            newest.Reverse();
            return Task.FromResult<IReadOnlyList<Reading>>(newest);
        }
    }

    /// <summary>As EfReadings counts them in SQL: the step is floor((at - from) / step), at most the last.</summary>
    public Task<IReadOnlyList<ReadingStep>> Steps(Guid thingId, string? driver, string? name, DateTimeOffset from, double stepSeconds, int points)
    {
        lock (_lock)
        {
            List<ReadingStep> steps = _r
                .Where(r => r.ThingId == thingId && r.At >= from && (driver is null || (r.Driver == driver && r.Name == name)))
                .GroupBy(r => (r.Driver, r.Name, Step: Math.Min((int)Math.Floor((r.At - from).TotalSeconds / stepSeconds), points - 1)))
                .Select(g => new ReadingStep(g.Key.Driver, g.Key.Name, g.Key.Step, g.Average(r => r.Value), g.Min(r => r.Value), g.Max(r => r.Value), g.Count()))
                .ToList();
            return Task.FromResult<IReadOnlyList<ReadingStep>>(steps);
        }
    }

    public Task<int> RemoveBefore(DateTimeOffset cut)
    {
        lock (_lock)
        {
            return Task.FromResult(_r.RemoveAll(r => r.At < cut));
        }
    }

    /// <summary>As the database's foreign key does when a thing is deleted.</summary>
    public void RemoveOf(Guid thingId)
    {
        lock (_lock)
        {
            _r.RemoveAll(r => r.ThingId == thingId);
        }
    }
}

public sealed class MemoryLinks : ILinks
{
    private readonly List<ThingLink> _links = [];
    private readonly object _lock = new();
    private long _ids;

    private static ThingLink Copy(ThingLink l) =>
        new(l.Id, l.ThingId, l.Began, l.LastHeard, l.Ended, l.EndReason, l.Boot, l.Restarted, l.Reset, l.Firmware, l.GatewayId, l.Ssid, l.Bssid,
            l.Channel, l.Ip, l.Rssi, l.Packets, l.Retries);

    public IReadOnlyList<ThingLink> All
    {
        get
        {
            lock (_lock)
            {
                return _links.Select(Copy).ToList();
            }
        }
    }

    public Task Add(ThingLink link)
    {
        lock (_lock)
        {
            // As the identity column does: the id is the database's, filled in on the link given.
            long id = ++_ids;
            typeof(ThingLink).GetField("<Id>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(link, id);
            _links.Add(Copy(link));
        }

        return Task.CompletedTask;
    }

    public Task<bool> Update(ThingLink link)
    {
        lock (_lock)
        {
            // As the database: a link that has ended is never written again.
            int i = _links.FindIndex(l => l.Id == link.Id && l.Ended is null);
            if (i < 0)
            {
                return Task.FromResult(false);
            }

            _links[i] = Copy(link);
            return Task.FromResult(true);
        }
    }

    public Task<ThingLink?> OpenOf(Guid thingId)
    {
        lock (_lock)
        {
            return Task.FromResult(_links.Where(l => l.ThingId == thingId && l.Ended is null).OrderByDescending(l => l.Began).Select(Copy).FirstOrDefault());
        }
    }

    public Task<IReadOnlyList<ThingLink>> Since(Guid thingId, DateTimeOffset since, int limit)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<ThingLink>>(_links
                .Where(l => l.ThingId == thingId && (l.Ended is null || l.Ended > since))
                .OrderByDescending(l => l.Began).Take(limit).Select(Copy).ToList());
        }
    }

    public Task<int> EndAllOpen(string reason)
    {
        lock (_lock)
        {
            List<ThingLink> open = _links.Where(l => l.Ended is null).ToList();
            foreach (ThingLink l in open)
            {
                l.End(l.LastHeard, reason);
            }

            return Task.FromResult(open.Count);
        }
    }

    public Task<int> RemoveBefore(DateTimeOffset cut)
    {
        lock (_lock)
        {
            return Task.FromResult(_links.RemoveAll(l => l.Ended is { } e && e < cut));
        }
    }
}

public sealed class MemoryDashboards : IDashboards
{
    private readonly Dictionary<Guid, Dashboard> _d = [];
    private readonly object _lock = new();

    private static Dashboard Copy(Dashboard d) => new(d.Id, d.OwnerId, d.Name, d.Columns, d.Tiles.ToList(), d.Created, d.Updated);

    public Task Add(Dashboard dashboard)
    {
        lock (_lock)
        {
            _d[dashboard.Id] = Copy(dashboard);
        }

        return Task.CompletedTask;
    }

    public Task<Dashboard?> ById(Guid id)
    {
        lock (_lock)
        {
            return Task.FromResult(_d.TryGetValue(id, out Dashboard? d) ? Copy(d) : null);
        }
    }

    public Task<IReadOnlyList<Dashboard>> ListOf(Guid ownerId)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<Dashboard>>(_d.Values.Where(d => d.OwnerId == ownerId).OrderBy(d => d.Name).Select(Copy).ToList());
        }
    }

    public Task<int> CountOf(Guid ownerId)
    {
        lock (_lock)
        {
            return Task.FromResult(_d.Values.Count(d => d.OwnerId == ownerId));
        }
    }

    public Task Update(Dashboard dashboard)
    {
        lock (_lock)
        {
            if (_d.ContainsKey(dashboard.Id))
            {
                _d[dashboard.Id] = Copy(dashboard);
            }
        }

        return Task.CompletedTask;
    }

    public Task Remove(Guid id)
    {
        lock (_lock)
        {
            _d.Remove(id);
        }

        return Task.CompletedTask;
    }

    public Task RemoveAllOf(Guid ownerId)
    {
        lock (_lock)
        {
            foreach (Guid id in _d.Values.Where(d => d.OwnerId == ownerId).Select(d => d.Id).ToList())
            {
                _d.Remove(id);
            }
        }

        return Task.CompletedTask;
    }
}

public sealed class MemoryScreens : IScreens
{
    private readonly Dictionary<(Guid, string), Screen> _s = [];
    private readonly object _lock = new();

    private static Screen Copy(Screen s) => new(s.ThingId, s.DeviceId, s.DashboardId, s.TimeZone, s.Updated);

    public Task<IReadOnlyList<Screen>> Of(Guid thingId)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<Screen>>(_s.Values.Where(s => s.ThingId == thingId).OrderBy(s => s.DeviceId).Select(Copy).ToList());
        }
    }

    public Task<int> Showing(Guid dashboardId)
    {
        lock (_lock)
        {
            return Task.FromResult(_s.Values.Count(s => s.DashboardId == dashboardId));
        }
    }

    public Task<Screen?> Get(Guid thingId, string deviceId)
    {
        lock (_lock)
        {
            return Task.FromResult(_s.TryGetValue((thingId, deviceId), out Screen? s) ? Copy(s) : null);
        }
    }

    public Task Save(Screen screen)
    {
        lock (_lock)
        {
            _s[(screen.ThingId, screen.DeviceId)] = Copy(screen);
        }

        return Task.CompletedTask;
    }

    public Task RemoveAllBut(Guid thingId, IReadOnlyList<string> deviceIds)
    {
        lock (_lock)
        {
            foreach ((Guid, string) key in _s.Keys.Where(k => k.Item1 == thingId && !deviceIds.Contains(k.Item2)).ToList())
            {
                _s.Remove(key);
            }
        }

        return Task.CompletedTask;
    }
}

public sealed class MemoryFirmwareUpdates : IFirmwareUpdates
{
    private readonly Dictionary<Guid, FirmwareUpdate> _u = [];
    // the ones an account's deletion took: saved after it, as in the database, they are not there to write
    private readonly HashSet<Guid> _removed = [];
    private readonly object _lock = new();

    private static FirmwareUpdate Copy(FirmwareUpdate u) => new(u.Id, u.OwnerId, u.ThingId, u.BuildId, u.Version, u.From, u.State, u.Size, u.Sent,
                                                                u.Words, u.Created, u.Started, u.Finished);

    public Task Add(FirmwareUpdate update)
    {
        lock (_lock)
        {
            _u.Add(update.Id, Copy(update));
        }

        return Task.CompletedTask;
    }

    public Task Save(FirmwareUpdate update)
    {
        lock (_lock)
        {
            if (_removed.Contains(update.Id))
            {
                return Task.CompletedTask;
            }

            if (!_u.ContainsKey(update.Id))
            {
                throw new InvalidOperationException("an update saved that was never added");
            }

            _u[update.Id] = Copy(update);
        }

        return Task.CompletedTask;
    }

    /// <summary>For the tests: an update as it is kept now.</summary>
    public FirmwareUpdate? ById(Guid id)
    {
        lock (_lock)
        {
            return _u.TryGetValue(id, out FirmwareUpdate? u) ? Copy(u) : null;
        }
    }

    public Task<FirmwareUpdate?> LastOf(Guid thingId)
    {
        lock (_lock)
        {
            FirmwareUpdate? last = _u.Values.Where(u => u.ThingId == thingId).OrderByDescending(u => u.Created).FirstOrDefault();
            return Task.FromResult(last is null ? null : Copy(last));
        }
    }

    public Task<IReadOnlyList<Guid>> Going()
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<Guid>>(_u.Values.Where(u => u.State is UpdateState.Waiting or UpdateState.Sending)
                .Select(u => u.BuildId).Distinct().ToList());
        }
    }

    public Task<IReadOnlyList<FirmwareUpdate>> OfOwner(Guid ownerId)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<FirmwareUpdate>>(_u.Values.Where(u => u.OwnerId == ownerId).OrderByDescending(u => u.Created)
                .Select(Copy).ToList());
        }
    }

    public Task RemoveAllOf(Guid ownerId)
    {
        lock (_lock)
        {
            foreach (Guid id in _u.Values.Where(u => u.OwnerId == ownerId).Select(u => u.Id).ToList())
            {
                _u.Remove(id);
                _removed.Add(id);
            }
        }

        return Task.CompletedTask;
    }
}

public sealed class MemoryFirmwareBuilds : IFirmwareBuilds
{
    private readonly Dictionary<Guid, FirmwareBuild> _b = [];
    // the ones an account's deletion took: saved after it, as in the database, they are not there to write
    private readonly HashSet<Guid> _removed = [];
    private readonly object _lock = new();

    private static FirmwareBuild Copy(FirmwareBuild b) => new(b.Id, b.OwnerId, b.ThingId, b.Chip, b.Key, b.Version, b.Commit, b.Dirty, b.State, b.Cached,
                                                              b.Size, b.Error, b.Created, b.Started, b.Finished);

    public Task Add(FirmwareBuild build)
    {
        lock (_lock)
        {
            _b.Add(build.Id, Copy(build));
        }

        return Task.CompletedTask;
    }

    public Task Save(FirmwareBuild build)
    {
        lock (_lock)
        {
            if (_removed.Contains(build.Id))
            {
                return Task.CompletedTask;
            }

            if (!_b.ContainsKey(build.Id))
            {
                throw new InvalidOperationException("a build saved that was never added");
            }

            _b[build.Id] = Copy(build);
        }

        return Task.CompletedTask;
    }

    public Task<FirmwareBuild?> ById(Guid id)
    {
        lock (_lock)
        {
            return Task.FromResult(_b.TryGetValue(id, out FirmwareBuild? b) ? Copy(b) : null);
        }
    }

    public Task<IReadOnlyList<FirmwareBuild>> Of(Guid thingId, int limit)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<FirmwareBuild>>(_b.Values.Where(b => b.ThingId == thingId).OrderByDescending(b => b.Created)
                .Take(limit).Select(Copy).ToList());
        }
    }

    public Task<IReadOnlyList<FirmwareBuild>> Unfinished()
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<FirmwareBuild>>(_b.Values.Where(b => b.State is BuildState.Queued or BuildState.Running)
                .OrderBy(b => b.Created).Select(Copy).ToList());
        }
    }

    public Task<int> CountSince(Guid ownerId, DateTimeOffset since)
    {
        lock (_lock)
        {
            return Task.FromResult(_b.Values.Count(b => b.OwnerId == ownerId && b.Created >= since && !b.Cached));
        }
    }

    public Task<IReadOnlySet<string>> KeysInUse(DateTimeOffset since, IReadOnlyCollection<Guid> builds)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlySet<string>>(_b.Values
                .Where(b => b.Created >= since || b.State is BuildState.Queued or BuildState.Running || builds.Contains(b.Id))
                .Select(b => b.Key).ToHashSet());
        }
    }

    public Task<IReadOnlyList<FirmwareBuild>> OfOwner(Guid ownerId)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<FirmwareBuild>>(_b.Values.Where(b => b.OwnerId == ownerId).OrderByDescending(b => b.Created)
                .Select(Copy).ToList());
        }
    }

    public Task RemoveAllOf(Guid ownerId)
    {
        lock (_lock)
        {
            foreach (Guid id in _b.Values.Where(b => b.OwnerId == ownerId).Select(b => b.Id).ToList())
            {
                _b.Remove(id);
                _removed.Add(id);
            }
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlySet<string>> KeysNamed(IReadOnlyCollection<string> keys)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlySet<string>>(_b.Values.Select(b => b.Key).Where(keys.Contains).ToHashSet());
        }
    }
}
