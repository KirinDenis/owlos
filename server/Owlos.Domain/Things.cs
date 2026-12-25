using System.Globalization;
using System.Text.RegularExpressions;

namespace Owlos.Domain;

/// <summary>What a property's value is: the thing says it in its report, the server checks every value a person sets against it.</summary>
public enum PropertyType { Text, Int, Float, Bool }

/// <summary>Read: only the thing writes it (a sensor). Write: a person may set it too (a relay, a fan, an interval).</summary>
public enum PropertyAccess { Read, Write }

/// <summary>
/// A thing (README.md 6): one controller - an ESP32 with the OWLOS firmware,
/// told by the server what is wired to it (docs/ARCHITECTURE.md 3) - that
/// belongs to one person. Its secret is its token: of the token only the
/// SHA-256 is kept (the HTTP report's bearer), of the secret only a sealed
/// box (the keys of its UDP sessions). It reports its properties; the ones a
/// person sets go back to it at once, or in the answer to its next report.
/// </summary>
public sealed class Thing
{
    /// <summary>A signer as text (Signer): 22 characters of base64url, its 16 bytes.</summary>
    public const int SignerLength = 22;

    public Guid Id { get; }
    public Guid OwnerId { get; }
    public string Name { get; private set; }
    public byte[] TokenHash { get; private set; }
    /// <summary>The secret sealed by the server (IBoardKeys); null for a thing made before the UDP protocol - a new token gives it one.</summary>
    public byte[]? KeyBox { get; private set; }
    /// <summary>The board's label as the thing says it ("" until it does).</summary>
    public string Board { get; private set; }
    public string Firmware { get; private set; }
    /// <summary>"esp32s3": what the thing says in its HELLO, or what the person chose before its first one.</summary>
    public string Chip { get; private set; } = "";
    /// <summary>Its WiFi MAC, "aa:bb:cc:dd:ee:ff".</summary>
    public string Mac { get; private set; } = "";
    /// <summary>
    /// Whose firmware it takes over the air, as its HELLO says (docs/PROTOCOL.md 12): the fingerprint of that key, 22
    /// characters of base64url; "" when it takes none - a firmware before it, no second app slot, or no signer given it
    /// over USB yet.
    /// </summary>
    public string Signer { get; private set; } = "";
    /// <summary>The last HELLO accepted: the thing's boot counter, and its HELLO count in that boot.</summary>
    public long HelloBoot { get; private set; }
    public long HelloCount { get; private set; }
    /// <summary>Why the thing last restarted, as its HELLO said (ResetReasons): "power_on", "brownout", "panic".</summary>
    public string LastReset { get; private set; } = "";
    /// <summary>Its declaration - its values by number - as the bytes it sent, and their CRC32.</summary>
    public byte[] Declared { get; private set; } = Array.Empty<byte>();
    public long DeclaredCrc { get; private set; }
    /// <summary>What is wired to it, as the person made it in the panel, and the CRC32 of its bytes (docs/PROTOCOL.md 6); 0: no wiring yet.</summary>
    public IReadOnlyList<WiringDevice> Wiring { get; private set; } = Array.Empty<WiringDevice>();
    public long WiringCrc { get; private set; }
    /// <summary>The CRC32 of the wiring the controller says it runs: when it is not WiringCrc, the new wiring has still to reach it.</summary>
    public long BoardWiringCrc { get; private set; }
    public DateTimeOffset Created { get; }
    public DateTimeOffset? LastSeen { get; private set; }
    /// <summary>
    /// When its last link ended (it said goodbye, went silent, got a new key, the
    /// server stopped): offline from then on, however recent LastSeen is, until it
    /// is heard again (LastSeen later than this).
    /// </summary>
    public DateTimeOffset? LeftAt { get; private set; }

    public Thing(Guid id, Guid ownerId, string name, byte[] tokenHash, string board, string firmware, DateTimeOffset created, DateTimeOffset? lastSeen)
    {
        Id = id;
        OwnerId = ownerId;
        Name = name;
        TokenHash = tokenHash;
        Board = board;
        Firmware = firmware;
        Created = created;
        LastSeen = lastSeen;
    }

    /// <summary>A thing as it was kept, every column of it (a store that is not EF's - the tests' memory - makes its copies with it).</summary>
    public static Thing Restore(Thing t)
    {
        Thing c = new Thing(t.Id, t.OwnerId, t.Name, t.TokenHash.ToArray(), t.Board, t.Firmware, t.Created, t.LastSeen);
        c.LeftAt = t.LeftAt;
        c.KeyBox = t.KeyBox?.ToArray();
        c.Chip = t.Chip;
        c.Mac = t.Mac;
        c.Signer = t.Signer;
        c.HelloBoot = t.HelloBoot;
        c.HelloCount = t.HelloCount;
        c.LastReset = t.LastReset;
        c.Declared = t.Declared.ToArray();
        c.DeclaredCrc = t.DeclaredCrc;
        c.Wiring = t.Wiring.ToList();
        c.WiringCrc = t.WiringCrc;
        c.BoardWiringCrc = t.BoardWiringCrc;
        return c;
    }

    public static Thing Enrol(Guid id, Guid ownerId, string name, byte[] tokenHash, byte[] keyBox, DateTimeOffset now)
    {
        Thing t = new Thing(id, ownerId, name, tokenHash, "", "", now, null);
        t.KeyBox = keyBox;
        return t;
    }

    public void Rename(string name) => Name = name;

    /// <summary>A new token and secret: the old ones stop working at once (a thing given away, a token that leaked).</summary>
    public void ReplaceToken(byte[] tokenHash, byte[] keyBox)
    {
        TokenHash = tokenHash;
        KeyBox = keyBox;
        HelloBoot = 0;
        HelloCount = 0;
    }

    /// <summary>The person says which chip it is, before the thing has said it (the pin pickers need it).</summary>
    public void ChooseChip(string chip) => Chip = chip;

    public void Reported(string board, string firmware, DateTimeOffset now)
    {
        Board = board;
        Firmware = firmware;
        LastSeen = now;
    }

    public void Heard(DateTimeOffset now)
    {
        if (LastSeen is null || now > LastSeen)
        {
            LastSeen = now;
        }
    }

    /// <summary>
    /// A HELLO's counters: taken when they are later than the last accepted
    /// ones - a later boot, or the same boot and a later HELLO. False for a
    /// copied HELLO, which must not end a live session.
    /// </summary>
    public bool TakeHello(long boot, long count)
    {
        if (boot < HelloBoot || (boot == HelloBoot && count <= HelloCount))
        {
            return false;
        }

        HelloBoot = boot;
        HelloCount = count;
        return true;
    }

    /// <summary>What the thing says of itself in its HELLO.</summary>
    public void Introduced(string chip, string firmware, string board, string mac, string reset, string signer, DateTimeOffset now)
    {
        Chip = chip;
        Firmware = firmware;
        Board = board;
        Mac = mac;
        LastReset = reset;
        Signer = signer;
        Heard(now);
    }

    public void Declare(byte[] entries, long crc)
    {
        Declared = entries;
        DeclaredCrc = crc;
    }

    /// <summary>A new wiring from the panel, already checked against the catalog; the controller gets it at once, or when it next says HELLO.</summary>
    public void Rewire(IReadOnlyList<WiringDevice> devices, long crc)
    {
        Wiring = devices;
        WiringCrc = crc;
    }

    /// <summary>The controller says it runs the wiring of this CRC (its HELLO, or the end of a transfer).</summary>
    public void Runs(long wiringCrc) => BoardWiringCrc = wiringCrc;

    /// <summary>Its link ended then (LeftAt); a later one never moves it back.</summary>
    public void Left(DateTimeOffset at)
    {
        if (LeftAt is null || at > LeftAt)
        {
            LeftAt = at;
        }
    }

    /// <summary>Online: it was heard within this time, and its link has not ended since.</summary>
    public bool IsOnline(DateTimeOffset now, TimeSpan within) => LastSeen is { } seen && now - seen < within && (LeftAt is null || LeftAt < seen);
}

/// <summary>
/// One property of one driver of a thing: what the thing reported last
/// (Value, ReportedAt) and what a person wants it to be (Desired) - two
/// values, never mixed. A wish the thing has carried out is forgotten; one it
/// has not carried out in DesireLife is forgotten too, so a wish never hangs
/// on for ever.
/// </summary>
public sealed class ThingProperty
{
    public static readonly TimeSpan DesireLife = TimeSpan.FromMinutes(10);

    public Guid ThingId { get; }
    public string Driver { get; }
    public string Name { get; }
    public PropertyType Type { get; private set; }
    public PropertyAccess Access { get; private set; }
    public string Unit { get; private set; }
    public string Value { get; private set; }
    public DateTimeOffset ReportedAt { get; private set; }
    public string? Desired { get; private set; }
    public DateTimeOffset? DesiredAt { get; private set; }
    /// <summary>When the last reading of this property went into the history.</summary>
    public DateTimeOffset? ReadingAt { get; private set; }

    public ThingProperty(Guid thingId, string driver, string name, PropertyType type, PropertyAccess access, string unit, string value,
                         DateTimeOffset reportedAt, string? desired, DateTimeOffset? desiredAt, DateTimeOffset? readingAt)
    {
        ThingId = thingId;
        Driver = driver;
        Name = name;
        Type = type;
        Access = access;
        Unit = unit;
        Value = value;
        ReportedAt = reportedAt;
        Desired = desired;
        DesiredAt = desiredAt;
        ReadingAt = readingAt;
    }

    public static ThingProperty First(Guid thingId, string driver, string name, PropertyType type, PropertyAccess access, string unit, string value,
                                      DateTimeOffset now) =>
        new(thingId, driver, name, type, access, unit, value, now, null, null, null);

    /// <summary>
    /// Whether this report's value goes into the history: at most one reading
    /// every so often, whatever the thing's report interval is.
    /// </summary>
    public bool TakeReading(DateTimeOffset now, TimeSpan every)
    {
        if (ReadingAt is { } last && now - last < every)
        {
            return false;
        }

        ReadingAt = now;
        return true;
    }

    /// <summary>The thing's word: what it is now. True when the wish was carried out or given up just now.</summary>
    public bool Report(PropertyType type, PropertyAccess access, string unit, string value, DateTimeOffset now)
    {
        Type = type;
        Access = access;
        Unit = unit;
        Value = value;
        ReportedAt = now;
        if (Desired is null)
        {
            return false;
        }

        bool done = PropertyValue.Same(type, Desired, value);
        bool tooOld = DesiredAt is { } at && now - at >= DesireLife;
        if (access == PropertyAccess.Read || done || tooOld)
        {
            Desired = null;
            DesiredAt = null;
            return true;
        }

        return false;
    }

    /// <summary>A person's wish, already normalised (PropertyValue.Normalize); the thing takes it with its next report.</summary>
    public void Desire(string value, DateTimeOffset now)
    {
        Desired = value;
        DesiredAt = now;
    }
}

/// <summary>One number of a property at one moment: the history behind a graph. Kept Things:KeepReadingsDays, then erased.</summary>
public sealed record Reading(long Id, Guid ThingId, string Driver, string Name, DateTimeOffset At, double Value);

/// <summary>A driver's or a property's id: a short word of small letters, digits and _, starting with a letter ("dht22", "temperature").</summary>
public static partial class PropertyId
{
    public const int MaxLength = 32;

    public static bool IsValid(string? id) => id is not null && Shape().IsMatch(id);

    [GeneratedRegex(@"^[a-z][a-z0-9_]{0,31}\z")]
    private static partial Regex Shape();
}

/// <summary>
/// The values of properties. Every value travels as text, in one written
/// form a C program on the board and the browser both read the same way:
/// numbers with a point and no thousands, booleans "true" and "false".
/// </summary>
public static class PropertyValue
{
    public const int MaxLength = 256;
    public const int MaxUnitLength = 16;

    /// <summary>The value in its one written form (trimmed), or null when it is missing, not of the type, too long, or has control characters.</summary>
    public static string? Normalize(PropertyType type, string? raw)
    {
        if (raw is null)
        {
            return null;
        }

        string text = raw.Trim();
        if (text.Length > MaxLength || text.Any(char.IsControl))
        {
            return null;
        }

        if (type == PropertyType.Int)
        {
            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n))
            {
                return n.ToString(CultureInfo.InvariantCulture);
            }

            return null;
        }

        if (type == PropertyType.Float)
        {
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d))
            {
                return d.ToString(CultureInfo.InvariantCulture);
            }

            return null;
        }

        if (type == PropertyType.Bool)
        {
            if (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1")
            {
                return "true";
            }

            if (text.Equals("false", StringComparison.OrdinalIgnoreCase) || text == "0")
            {
                return "false";
            }

            return null;
        }

        return text;
    }

    /// <summary>Whether values of the type go into the history: ints, floats and bools (Number).</summary>
    public static bool IsNumber(PropertyType type) => type == PropertyType.Bool || type == PropertyType.Int || type == PropertyType.Float;

    /// <summary>The number of a value for the history: ints and floats as they are, a bool as 1 or 0; null for text.</summary>
    public static double? Number(PropertyType type, string value)
    {
        if (type == PropertyType.Bool)
        {
            return value == "true" ? 1 : 0;
        }

        if (type == PropertyType.Int || type == PropertyType.Float)
        {
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d))
            {
                return d;
            }
        }

        return null;
    }

    /// <summary>Whether two values are one: "21.50" and "21.5" are, for a float.</summary>
    public static bool Same(PropertyType type, string a, string b)
    {
        string? x = Normalize(type, a);
        string? y = Normalize(type, b);
        return x is not null && x == y;
    }

    /// <summary>A unit as the thing names it ("C", "ppm", "%"): short, no control characters.</summary>
    public static bool IsUnit(string? unit) => unit is not null && unit.Length <= MaxUnitLength && !unit.Any(char.IsControl);

    public static bool TryType(string? text, out PropertyType type)
    {
        switch (text)
        {
            case "text":
                type = PropertyType.Text;
                return true;
            case "int":
                type = PropertyType.Int;
                return true;
            case "float":
                type = PropertyType.Float;
                return true;
            case "bool":
                type = PropertyType.Bool;
                return true;
            default:
                type = PropertyType.Text;
                return false;
        }
    }

    public static bool TryAccess(string? text, out PropertyAccess access)
    {
        switch (text)
        {
            case "read":
                access = PropertyAccess.Read;
                return true;
            case "write":
                access = PropertyAccess.Write;
                return true;
            default:
                access = PropertyAccess.Read;
                return false;
        }
    }

    public static string Of(PropertyType type) => type switch
    {
        PropertyType.Int => "int",
        PropertyType.Float => "float",
        PropertyType.Bool => "bool",
        _ => "text",
    };

    public static string Of(PropertyAccess access) => access == PropertyAccess.Write ? "write" : "read";
}

/// <summary>The activity kinds of things, stable strings in the database.</summary>
public static class ThingActivity
{
    public const string Enrolled = "thing:enrolled";
    public const string Renamed = "thing:renamed";
    public const string Deleted = "thing:deleted";
    public const string NewToken = "thing:new_token";
    public const string Set = "thing:set";
    public const string Wired = "thing:wired";
    public const string Screen = "thing:screen";
    public const string DashboardMade = "dashboard:made";
    public const string DashboardChanged = "dashboard:changed";
    public const string DashboardDeleted = "dashboard:deleted";
}
