using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

// Things (README.md 6): a person's own controllers. The person's side takes
// the Authed the server found for the request's cookie and sees only that
// person's things - another's answers "not found", never "not yours". The
// thing's side (AuthenticateThing, ReportThing) takes the thing its token
// belongs to.

/// <summary>
/// A controller as the panel shows it. Rssi is its WiFi signal now (its
/// sys.rssi), Problems what is wrong with it in words, both only where the
/// properties were looked at (the list, the card).
/// </summary>
public sealed record ThingView(Guid Id, string Name, string Board, string Firmware, string Chip, DateTimeOffset Created, DateTimeOffset? LastSeen,
                               bool Online, bool HasKey, int Devices, bool WiringOnBoard, string LastReset, int? Rssi, IReadOnlyList<string> Problems);

public sealed record PropertyView(string Driver, string Name, string Type, string Access, string Unit, string Value, DateTimeOffset ReportedAt,
                                  string? Desired, DateTimeOffset? DesiredAt);

public sealed record ThingCardView(ThingView Thing, IReadOnlyList<PropertyView> Properties);

/// <summary>A thing with its token and its setup line - the only time they are shown.</summary>
/// <summary>A thing with its new token and setup line, shown once; Signer, this server's, which the panel gives the controller over USB with its line (docs/PROTOCOL.md 12).</summary>
public sealed record ThingWithToken(ThingView Thing, string Token, string SetupLine, string Signer);

public sealed record ReadingView(DateTimeOffset At, double Value);

/// <summary>The views the person's side answers with, made in one place.</summary>
public static class ThingViews
{
    public static ThingView Of(Thing t, DateTimeOffset now, TimeSpan online) => Of(t, now, online, null);

    /// <summary>The view, with the signal and the problems read from the thing's properties when they are given.</summary>
    public static ThingView Of(Thing t, DateTimeOffset now, TimeSpan online, IReadOnlyList<ThingProperty>? properties)
    {
        bool isOnline = t.IsOnline(now, online);
        int? rssi = null;
        List<string> problems = new List<string>();
        if (properties is not null)
        {
            ThingProperty? signal = properties.FirstOrDefault(p => p.Driver == WiringDevice.SystemId && p.Name == "rssi");
            if (isOnline && signal is not null && int.TryParse(signal.Value, System.Globalization.CultureInfo.InvariantCulture, out int dbm) && dbm != 0)
            {
                rssi = dbm;
            }

            foreach (ThingProperty p in properties.Where(p => p.Name == "state" && p.Driver != WiringDevice.SystemId))
            {
                string? said = DeviceState.Problem(p.Value);
                if (said is not null && t.Wiring.Any(d => d.Id == p.Driver))
                {
                    problems.Add($"{p.Driver}: {said}");
                }
            }
        }

        bool onBoard = t.WiringCrc == t.BoardWiringCrc;
        if (!onBoard && isOnline && t.KeyBox is not null)
        {
            problems.Add("The new wiring has not reached it yet.");
        }

        return new ThingView(t.Id, t.Name, t.Board, t.Firmware, t.Chip, t.Created, t.LastSeen, isOnline, t.KeyBox is not null, t.Wiring.Count, onBoard,
                             t.LastReset, rssi, problems);
    }

    public static PropertyView Of(ThingProperty p) =>
        new(p.Driver, p.Name, PropertyValue.Of(p.Type), PropertyValue.Of(p.Access), p.Unit, p.Value, p.ReportedAt, p.Desired, p.DesiredAt);

    /// <summary>The person's own thing, or null - also for a thing of someone else (the answer is "not found" either way).</summary>
    public static async Task<Thing?> Mine(Accounts a, Authed me, Guid id)
    {
        Thing? t = await a.Things.ById(id);
        if (t is null || t.OwnerId != me.User.Id)
        {
            return null;
        }

        return t;
    }

    public static readonly Error NoSuchThing = new(Errors.NotFound, "You have no such thing.");
    public static readonly Error NoSuchProperty = new(Errors.NotFound, "That thing has no such property.");

    public static Error BadName => new(Errors.BadName, $"A thing's name is 1 to {DisplayName.MaxLength} characters, letters and signs.");
}

/// <summary>A new controller: its name, and its chip if the person knows it already (the pin pickers need it; its HELLO says it anyway).</summary>
public sealed record EnrolRequest(string? Name, string? Chip = null);

/// <summary>POST /api/things {name, chip}: a new thing of mine, its token and its setup line, shown once.</summary>
public sealed class EnrolThing
{
    private readonly Accounts _accounts;
    private readonly IBoardKeys _keys;
    private readonly SetupLines _lines;
    private readonly Catalog _catalog;
    private readonly FirmwareSigner _signer;
    private readonly ThingsOptions _options;

    public EnrolThing(Accounts accounts, IBoardKeys keys, SetupLines lines, Catalog catalog, FirmwareSigner signer, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _keys = keys;
        _lines = lines;
        _catalog = catalog;
        _signer = signer;
        _options = options.Value;
    }

    public async Task<Result<ThingWithToken>> Handle(Authed me, EnrolRequest r, Caller caller)
    {
        if (!me.User.CanEnrol)
        {
            return Result<ThingWithToken>.Fail(Errors.NotVerified, "Verify your e-mail first: the link is in your mail.");
        }

        if (!DisplayName.TryNormalize(r.Name, "", out string? name) || name.Length == 0)
        {
            return ThingViews.BadName;
        }

        string chip = (r.Chip ?? "").Trim();
        if (chip.Length > 0 && _catalog.Chip(chip) is not { Partner: false })
        {
            return Result<ThingWithToken>.Fail(Errors.BadRequest, $"chip: one of {string.Join(", ", _catalog.ControllerChips.Select(c => c.Id))}, or none.");
        }

        if (await _accounts.Things.CountOf(me.User.Id) >= _options.MaxThingsPerPerson)
        {
            return Result<ThingWithToken>.Fail(Errors.TooMany, $"One person may have {_options.MaxThingsPerPerson} things.");
        }

        (byte[] secret, string token, byte[] hash) = _accounts.NewThingSecret();
        Guid id = _accounts.NewId();
        Thing t = Thing.Enrol(id, me.User.Id, name, hash, _keys.Seal(id, secret), _accounts.Now);
        t.ChooseChip(chip);
        await _accounts.Things.Add(t);
        await _accounts.Log(me.User.Id, ThingActivity.Enrolled, caller, t.Id.ToString());
        return Result<ThingWithToken>.Success(new ThingWithToken(ThingViews.Of(t, _accounts.Now, _options.Online), token, _lines.For(t.Id, token),
                                                                 _signer.Fingerprint));
    }
}

/// <summary>GET /api/things: my things, by name, each with its signal and its problems.</summary>
public sealed class ListThings
{
    private readonly Accounts _accounts;
    private readonly ThingsOptions _options;

    public ListThings(Accounts accounts, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _options = options.Value;
    }

    public async Task<Result<IReadOnlyList<ThingView>>> Handle(Authed me)
    {
        IReadOnlyList<Thing> things = await _accounts.Things.ListOf(me.User.Id);
        ILookup<Guid, ThingProperty> properties = (await _accounts.Things.PropertiesOf(me.User.Id)).ToLookup(p => p.ThingId);
        DateTimeOffset now = _accounts.Now;
        List<ThingView> views = things.Select(t => ThingViews.Of(t, now, _options.Online, properties[t.Id].ToList())).ToList();
        return Result<IReadOnlyList<ThingView>>.Success(views);
    }
}

/// <summary>GET /api/things/{id}: one of my things with all its properties.</summary>
public sealed class GetThing
{
    private readonly Accounts _accounts;
    private readonly ThingsOptions _options;

    public GetThing(Accounts accounts, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _options = options.Value;
    }

    public async Task<Result<ThingCardView>> Handle(Authed me, Guid id)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        IReadOnlyList<ThingProperty> properties = await _accounts.Things.Properties(t.Id);
        List<PropertyView> views = properties.Select(ThingViews.Of).ToList();
        return Result<ThingCardView>.Success(new ThingCardView(ThingViews.Of(t, _accounts.Now, _options.Online, properties), views));
    }
}

public sealed record RenameThingRequest(string? Name);

/// <summary>PATCH /api/things/{id} {name}.</summary>
public sealed class RenameThing
{
    private readonly Accounts _accounts;
    private readonly ThingsOptions _options;

    public RenameThing(Accounts accounts, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _options = options.Value;
    }

    public async Task<Result<ThingView>> Handle(Authed me, Guid id, RenameThingRequest r, Caller caller)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        if (!DisplayName.TryNormalize(r.Name, "", out string? name) || name.Length == 0)
        {
            return ThingViews.BadName;
        }

        if (name != t.Name)
        {
            t.Rename(name);
            await _accounts.Things.Update(t);
            await _accounts.Log(me.User.Id, ThingActivity.Renamed, caller, t.Id.ToString());
        }

        return Result<ThingView>.Success(ThingViews.Of(t, _accounts.Now, _options.Online));
    }
}

/// <summary>DELETE /api/things/{id}: the thing, its properties and its history are gone; its token works no more.</summary>
public sealed class DeleteThing
{
    private readonly Accounts _accounts;

    public DeleteThing(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<Done>> Handle(Authed me, Guid id, Caller caller)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        await _accounts.Things.Remove(t.Id);
        await _accounts.Log(me.User.Id, ThingActivity.Deleted, caller, t.Id.ToString());
        _accounts.Live.Publish(new LiveEvent(LiveKind.Removed, t.OwnerId, t.Id, "", "", "", _accounts.Now));
        return Done.Ok;
    }
}

/// <summary>POST /api/things/{id}/token: a new token and secret, and the setup line, shown once; the old ones stop working at once.</summary>
public sealed class NewThingToken
{
    private readonly Accounts _accounts;
    private readonly IBoardKeys _keys;
    private readonly SetupLines _lines;
    private readonly FirmwareSigner _signer;
    private readonly ThingsOptions _options;

    public NewThingToken(Accounts accounts, IBoardKeys keys, SetupLines lines, FirmwareSigner signer, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _keys = keys;
        _lines = lines;
        _signer = signer;
        _options = options.Value;
    }

    public async Task<Result<ThingWithToken>> Handle(Authed me, Guid id, Caller caller)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        (byte[] secret, string token, byte[] hash) = _accounts.NewThingSecret();
        t.ReplaceToken(hash, _keys.Seal(t.Id, secret));
        await _accounts.Things.Rekey(t);
        await _accounts.Log(me.User.Id, ThingActivity.NewToken, caller, t.Id.ToString());
        _accounts.Live.Publish(new LiveEvent(LiveKind.Key, t.OwnerId, t.Id, "", "", "", _accounts.Now));
        return Result<ThingWithToken>.Success(new ThingWithToken(ThingViews.Of(t, _accounts.Now, _options.Online), token, _lines.For(t.Id, token),
                                                                 _signer.Fingerprint));
    }
}

public sealed record SetPropertyRequest(string? Value);

/// <summary>
/// PUT /api/things/{id}/properties/{driver}/{name} {value}: a wish. It is
/// checked against the property's type now; a controller on UDP gets it at
/// once (SET), one on HTTPS with its next report; the wish is forgotten once
/// the thing reports it done.
/// </summary>
public sealed class SetProperty
{
    private readonly Accounts _accounts;

    public SetProperty(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<PropertyView>> Handle(Authed me, Guid id, string driver, string name, SetPropertyRequest r, Caller caller)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        ThingProperty? p = await _accounts.Things.Property(t.Id, driver, name);
        if (p is null)
        {
            return ThingViews.NoSuchProperty;
        }

        if (p.Access != PropertyAccess.Write)
        {
            return Result<PropertyView>.Fail(Errors.ReadOnly, $"{driver}.{name} is only reported by the thing; it cannot be set.");
        }

        string? value = PropertyValue.Normalize(p.Type, r.Value);
        if (value is null)
        {
            return Result<PropertyView>.Fail(Errors.BadValue, $"{driver}.{name} takes a value of type {PropertyValue.Of(p.Type)}.");
        }

        p.Desire(value, _accounts.Now);
        await _accounts.Things.Desire(t.Id, driver, name, value, p.DesiredAt!.Value);
        await _accounts.Log(me.User.Id, ThingActivity.Set, caller, $"{t.Id} {driver}.{name}");
        _accounts.Live.Publish(new LiveEvent(LiveKind.Wish, t.OwnerId, t.Id, driver, name, value, _accounts.Now));
        return Result<PropertyView>.Success(ThingViews.Of(p));
    }
}

/// <summary>GET /api/things/{id}/readings/{driver}/{name}?hours=24: the history of one number, oldest first.</summary>
public sealed class GetReadings
{
    private readonly Accounts _accounts;
    private readonly IReadings _readings;
    private readonly ThingsOptions _options;

    public GetReadings(Accounts accounts, IReadings readings, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _readings = readings;
        _options = options.Value;
    }

    public async Task<Result<IReadOnlyList<ReadingView>>> Handle(Authed me, Guid id, string driver, string name, int hours)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        int maxHours = _options.KeepReadingsDays * 24;
        if (hours < 1 || hours > maxHours)
        {
            return Fails.BadRequest($"hours: 1 to {maxHours}.");
        }

        IReadOnlyList<Reading> rows = await _readings.Since(t.Id, driver, name, _accounts.Now.AddHours(-hours), _options.MaxReadings);
        List<ReadingView> views = rows.Select(x => new ReadingView(x.At, x.Value)).ToList();
        return Result<IReadOnlyList<ReadingView>>.Success(views);
    }
}

/// <summary>
/// The thing's sign-in: its token (Authorization: Bearer) names it. A thing
/// of a blocked account is refused too, as the person would be.
/// </summary>
public sealed class AuthenticateThing
{
    private readonly Accounts _accounts;

    public AuthenticateThing(Accounts accounts)
    {
        _accounts = accounts;
    }

    public static readonly Error BadToken = new(Errors.BadThingToken, "That is no thing's token. Enrol the thing again, or give it its new token.");

    public async Task<Result<Thing>> Handle(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length is < 20 or > 100)
        {
            return BadToken;
        }

        Thing? t = await _accounts.Things.ByTokenHash(Accounts.HashToken(token));
        if (t is null)
        {
            return BadToken;
        }

        User? owner = await _accounts.Users.ById(t.OwnerId);
        if (owner is not { IsActive: true })
        {
            return Fails.Blocked;
        }

        return Result<Thing>.Success(t);
    }
}

public sealed record ReportedProperty(string? Driver, string? Name, string? Type, string? Access, string? Unit, string? Value);

/// <summary>A report; Via says how it came ("http", "udp"), for the online event - never from the JSON (the HTTP endpoint sets it).</summary>
public sealed record ReportRequest(string? Board, string? Firmware, IReadOnlyList<ReportedProperty>? Properties)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Via { get; init; } = "http";
}

public sealed record DesiredView(string Driver, string Name, string Value);

/// <summary>The answer to a report: the wishes the thing has still to carry out, and when to report again.</summary>
public sealed record ReportAnswer(IReadOnlyList<DesiredView> Desired, int ReportEverySeconds);

/// <summary>
/// POST /api/thing/report: the thing says what its properties are now. Each
/// one is checked (ids, type, access, unit, value) before anything is kept -
/// one bad property refuses the whole report, naming it. The numbers go to
/// the history; the answer carries the wishes still open.
/// </summary>
public sealed class ReportThing
{
    public const int MaxLabelLength = 40;

    private readonly Accounts _accounts;
    private readonly IReadings _readings;
    private readonly ThingsOptions _options;

    public ReportThing(Accounts accounts, IReadings readings, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _readings = readings;
        _options = options.Value;
    }

    private sealed record Checked(string Driver, string Name, PropertyType Type, PropertyAccess Access, string Unit, string Value);

    public async Task<Result<ReportAnswer>> Handle(Thing t, ReportRequest r)
    {
        string board = (r.Board ?? "").Trim();
        string firmware = (r.Firmware ?? "").Trim();
        if (board.Length > MaxLabelLength || board.Any(char.IsControl) || firmware.Length > MaxLabelLength || firmware.Any(char.IsControl))
        {
            return Fails.BadRequest($"board and firmware: {MaxLabelLength} characters at most, no control characters.");
        }

        IReadOnlyList<ReportedProperty> reported = r.Properties ?? Array.Empty<ReportedProperty>();
        if (reported.Count > _options.MaxProperties)
        {
            return Result<ReportAnswer>.Fail(Errors.BadProperty, $"A report carries {_options.MaxProperties} properties at most.");
        }

        List<Checked> items = new List<Checked>();
        HashSet<string> seen = new HashSet<string>();
        foreach (ReportedProperty p in reported)
        {
            Result<Checked> c = Check(p);
            if (!c.Ok)
            {
                return c.Error!;
            }

            Checked item = c.Value!;
            if (!seen.Add(item.Driver + "." + item.Name))
            {
                return Result<ReportAnswer>.Fail(Errors.BadProperty, $"{item.Driver}.{item.Name} is in the report twice.");
            }

            items.Add(item);
        }

        DateTimeOffset now = _accounts.Now;
        bool wasOnline = t.IsOnline(now, _options.Online);
        Dictionary<string, ThingProperty> known = new Dictionary<string, ThingProperty>();
        foreach (ThingProperty p in await _accounts.Things.Properties(t.Id))
        {
            known[p.Driver + "." + p.Name] = p;
        }

        int newOnes = items.Count(i => !known.ContainsKey(i.Driver + "." + i.Name));
        if (known.Count + newOnes > _options.MaxProperties)
        {
            return Result<ReportAnswer>.Fail(Errors.BadProperty, $"One thing has {_options.MaxProperties} properties at most.");
        }

        // The readings budget (Things:ReadingsPerDay): a thing of many numbers keeps a reading of each less often, never none.
        int numbers = known.Values.Count(p => PropertyValue.IsNumber(p.Type))
                      + items.Count(i => !known.ContainsKey(i.Driver + "." + i.Name) && PropertyValue.IsNumber(i.Type));
        TimeSpan every = _options.ReadingEveryFor(numbers);
        List<ThingProperty> changed = new List<ThingProperty>();
        // the wishes this report carried out or gave up: by when each was made, so a newer one is not forgotten with it
        List<(string Driver, string Name, DateTimeOffset MadeAt)> done = new List<(string Driver, string Name, DateTimeOffset MadeAt)>();
        List<Reading> readings = new List<Reading>();
        List<LiveEvent> news = new List<LiveEvent>();
        foreach (Checked i in items)
        {
            string key = i.Driver + "." + i.Name;
            if (known.TryGetValue(key, out ThingProperty? p))
            {
                string before = p.Value;
                DateTimeOffset? wishMade = p.DesiredAt;
                bool wishOver = p.Report(i.Type, i.Access, i.Unit, i.Value, now);
                if (wishOver && wishMade is { } made)
                {
                    done.Add((i.Driver, i.Name, made));
                }

                if (before != p.Value || wishOver)
                {
                    news.Add(new LiveEvent(LiveKind.Value, t.OwnerId, t.Id, i.Driver, i.Name, i.Value, now));
                }
            }
            else
            {
                p = ThingProperty.First(t.Id, i.Driver, i.Name, i.Type, i.Access, i.Unit, i.Value, now);
                known[key] = p;
                news.Add(new LiveEvent(LiveKind.Value, t.OwnerId, t.Id, i.Driver, i.Name, i.Value, now));
            }

            changed.Add(p);
            double? number = PropertyValue.Number(i.Type, i.Value);
            if (number is not null && p.TakeReading(now, every))
            {
                readings.Add(new Reading(0, t.Id, i.Driver, i.Name, now, number.Value));
            }
        }

        if (changed.Count > 0)
        {
            await _accounts.Things.SaveReported(t.Id, changed);
        }

        foreach ((string driver, string name, DateTimeOffset madeAt) in done)
        {
            await _accounts.Things.WishDone(t.Id, driver, name, madeAt);
        }

        if (readings.Count > 0)
        {
            await _readings.Add(readings);
        }

        t.Reported(board, firmware, now);
        await _accounts.Things.SaveBoardSide(t);
        if (!wasOnline)
        {
            _accounts.Live.Publish(new LiveEvent(LiveKind.Online, t.OwnerId, t.Id, "", "", r.Via, now));
        }

        foreach (LiveEvent e in news)
        {
            _accounts.Live.Publish(e);
        }

        List<DesiredView> desired = known.Values
            .Where(p => p.Desired is not null)
            .Select(p => new DesiredView(p.Driver, p.Name, p.Desired!))
            .ToList();
        return Result<ReportAnswer>.Success(new ReportAnswer(desired, _options.ReportEverySeconds));
    }

    private static Result<Checked> Check(ReportedProperty p)
    {
        if (!PropertyId.IsValid(p.Driver) || !PropertyId.IsValid(p.Name))
        {
            return Result<Checked>.Fail(Errors.BadProperty,
                $"'{Shown(p.Driver)}.{Shown(p.Name)}': a driver and a property are each a short word of small letters, digits and _, starting with a letter.");
        }

        string where = p.Driver + "." + p.Name;
        if (!PropertyValue.TryType(p.Type, out PropertyType type))
        {
            return Result<Checked>.Fail(Errors.BadProperty, $"{where}: type is text, int, float or bool.");
        }

        PropertyAccess access = PropertyAccess.Read;
        if (p.Access is not null && !PropertyValue.TryAccess(p.Access, out access))
        {
            return Result<Checked>.Fail(Errors.BadProperty, $"{where}: access is read or write.");
        }

        string unit = (p.Unit ?? "").Trim();
        if (!PropertyValue.IsUnit(unit))
        {
            return Result<Checked>.Fail(Errors.BadProperty, $"{where}: a unit is {PropertyValue.MaxUnitLength} characters at most.");
        }

        string? value = PropertyValue.Normalize(type, p.Value);
        if (value is null)
        {
            return Result<Checked>.Fail(Errors.BadValue, $"{where}: the value is not of type {PropertyValue.Of(type)}.");
        }

        return Result<Checked>.Success(new Checked(p.Driver!, p.Name!, type, access, unit, value));
    }

    /// <summary>A part of a refused id, short and printable, for the message.</summary>
    private static string Shown(string? s)
    {
        string text = new string((s ?? "").Where(c => !char.IsControl(c)).ToArray());
        return text.Length <= PropertyId.MaxLength ? text : text[..PropertyId.MaxLength] + "...";
    }
}
