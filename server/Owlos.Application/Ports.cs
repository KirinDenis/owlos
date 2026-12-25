using Owlos.Domain;

namespace Owlos.Application;

// The ports (README.md 1): what the use cases need from the outside world.
// Infrastructure implements them on PostgreSQL, the clock, the mail; the
// tests implement them in memory.

/// <summary>
/// The admin's search: Text matches the display name; EmailKey finds the one
/// account of an address the admin typed (hashed by ListUsers - addresses are
/// never kept, so they cannot be searched by a part).
/// </summary>
public sealed record UserQuery(string? Text = null, UserState? State = null, bool? Verified = null, int? ActiveDays = null,
                               int Limit = 50, int Offset = 0, byte[]? EmailKey = null);

public sealed record UserStats(int Total, int Verified, int Active1, int Active7, int Active30, int Blocked, int Admins);

public sealed record DayCount(DateOnly Day, int Count);

public interface IUsers
{
    Task<User?> ById(Guid id);
    /// <summary>By the e-mail key (EmailKeys.Of of the normalised address); deleted accounts have none.</summary>
    Task<User?> ByEmailKey(byte[] emailKey);
    /// <summary>False when the e-mail key is someone's already.</summary>
    Task<bool> Add(User user);
    /// <summary>False when a changed e-mail key turned out to be someone's (a race lost).</summary>
    Task<bool> Update(User user);
    /// <summary>
    /// Its last_seen alone, moved on to `at` (never back, never on a deleted account): a sign-in or a request writes nothing
    /// else of a row another may have changed since it was read (a block, a new name).
    /// </summary>
    Task MarkSeen(Guid id, DateTimeOffset at);
    /// <summary>Its password hash alone, and only while it is still `was`: false when it changed meanwhile (a reset, say).</summary>
    Task<bool> ChangePasswordHash(Guid id, string was, string hash);
    Task<IReadOnlyList<User>> Search(UserQuery query, DateTimeOffset now);
    Task<UserStats> Stats(DateTimeOffset now);
    /// <summary>Active accounts made before then whose address was never confirmed, the oldest first, at most limit of them.</summary>
    Task<IReadOnlyList<User>> Unverified(DateTimeOffset before, int limit);
    /// <summary>The sign-in identities (Google later) of an account being deleted.</summary>
    Task RemoveIdentities(Guid userId);
}

public interface ISessions
{
    Task Add(Session session);
    Task<Session?> ByTokenHash(byte[] tokenHash);
    Task<Session?> ById(Guid id);
    Task Update(Session session);
    Task Remove(Guid id);
    /// <summary>Every session of an account but `except` - how many ended.</summary>
    Task<int> RemoveAllOf(Guid userId, Guid? except = null, SessionKind? kind = null);
    Task<IReadOnlyList<Session>> ListOf(Guid userId);
    /// <summary>Every live session of a kind (an admin's: not idle past Session.AdminIdle), last used first.</summary>
    Task<IReadOnlyList<Session>> LiveOfKind(SessionKind kind, DateTimeOffset now);
    Task<int> RemoveExpired(DateTimeOffset now);
}

public interface ITokens
{
    Task Add(OneTimeToken token);
    /// <summary>A live token by its hash, not taken.</summary>
    Task<OneTimeToken?> Find(byte[] hash, IReadOnlyCollection<TokenPurpose> purposes, DateTimeOffset now);
    /// <summary>Takes (deletes) a live token - only one caller ever gets it.</summary>
    Task<OneTimeToken?> Take(byte[] hash, IReadOnlyCollection<TokenPurpose> purposes, DateTimeOffset now);
    Task RemoveAllOf(Guid userId, TokenPurpose? purpose = null);
    Task<int> RemoveExpired(DateTimeOffset now);
}

public interface IBans
{
    Task Add(Ban ban);
    Task<IReadOnlyList<Ban>> Active(DateTimeOffset now, BanKind? kind = null);
    /// <summary>How many bans this target has had since then - the level of the next one.</summary>
    Task<int> CountSince(BanKind kind, string target, DateTimeOffset since);
    Task<Ban?> Lift(Guid id, DateTimeOffset now);
    Task<int> LiftAllOf(BanKind kind, string target, DateTimeOffset now);
    /// <summary>Blocks that ended (lifted, or run out) and began before the cut: they make no next block longer any more - how many went.</summary>
    Task<int> RemoveEnded(DateTimeOffset cut, DateTimeOffset now);
}

public interface IActivity
{
    Task Add(ActivityEvent e);
    Task<IReadOnlyList<ActivityEvent>> ListOf(Guid userId, int limit);
    /// <summary>A deleted account's activity: no user, no address.</summary>
    Task Anonymise(Guid userId);
    /// <summary>Addresses older than the cut are erased (README.md 3, KeepDays).</summary>
    Task<int> EraseAddressesBefore(DateTimeOffset cut);
    /// <summary>The activity older than the cut is erased (Privacy:KeepActivityDays) - how many went.</summary>
    Task<int> RemoveBefore(DateTimeOffset cut);
    Task<IReadOnlyList<DayCount>> PerDay(string kind, DateTimeOffset since);
    /// <summary>The last sign-ins to the admin, made and refused (login_failed with detail "admin": a wrong password at the admin; "totp": an admin account's wrong code), newest first.</summary>
    Task<IReadOnlyList<ActivityEvent>> AdminSignIns(int limit);
}

/// <summary>An admin's authenticator secret and the last time step used (no code works twice).</summary>
public interface IAdminSecrets
{
    Task<(byte[] Secret, long LastStep)?> Get(Guid userId);
    Task Set(Guid userId, byte[] secret, DateTimeOffset now);
    /// <summary>Moves the last used step forward; false when that step (or a later one) was used already.</summary>
    Task<bool> Use(Guid userId, long step);
    Task Remove(Guid userId);
}

/// <summary>
/// The lockout's counts (LoginThrottle), by a key that holds no e-mail
/// address (Accounts.LockKeys: "login:" or "admin:" + the e-mail key in hex,
/// and for one network ":" + it). Each call is one atomic step, so two
/// sign-ins at once cannot both count as the first.
/// </summary>
public interface ILoginLocks
{
    /// <summary>When the key is locked now, until when.</summary>
    Task<DateTimeOffset?> LockedUntil(string key, DateTimeOffset now);
    /// <summary>One more fail - counting again from 1 when the first was longer ago than the window; the count now.</summary>
    Task<int> AddFail(string key, DateTimeOffset now, TimeSpan window);
    /// <summary>Locks the key and starts its count again.</summary>
    Task Lock(string key, DateTimeOffset now, DateTimeOffset until);
    Task Remove(string key);
    /// <summary>Keys neither locked nor counting any more - how many went.</summary>
    Task<int> RemoveOld(DateTimeOffset now, TimeSpan window);
}

public sealed record ThingStats(int Total, int Online, int Properties);

/// <summary>The things and their properties (README.md 6).</summary>
public interface IThings
{
    Task Add(Thing thing);
    Task<Thing?> ById(Guid id);
    /// <summary>The thing whose token this is (a token's SHA-256): how a thing signs in.</summary>
    Task<Thing?> ByTokenHash(byte[] tokenHash);
    /// <summary>A person's things, by name.</summary>
    Task<IReadOnlyList<Thing>> ListOf(Guid ownerId);
    Task<int> CountOf(Guid ownerId);
    /// <summary>The columns the person sets: name, chip, wiring. Only those: a person's edit never writes back what the controller said meanwhile.</summary>
    Task Update(Thing thing);
    /// <summary>A new token and secret, and the HELLO counters started again.</summary>
    Task Rekey(Thing thing);
    /// <summary>The thing, its properties and its readings.</summary>
    Task Remove(Guid id);
    /// <summary>Every thing of an account being deleted, with their properties and readings - how many went.</summary>
    Task<int> RemoveAllOf(Guid ownerId);
    Task<IReadOnlyList<ThingProperty>> Properties(Guid thingId);
    /// <summary>The properties of all of a person's things at once (the list of controllers).</summary>
    Task<IReadOnlyList<ThingProperty>> PropertiesOf(Guid ownerId);
    Task<ThingProperty?> Property(Guid thingId, string driver, string name);
    /// <summary>
    /// What a report says of one thing's properties: new ones are added; of the known ones, what it says and only that (type, access,
    /// unit, value, when, the last reading) - never a person's wish, which may be newer than what the report read.
    /// </summary>
    Task SaveReported(Guid thingId, IReadOnlyList<ThingProperty> properties);
    /// <summary>A person's wish for a property: those two columns only, so a report going at the same time keeps its value.</summary>
    Task Desire(Guid thingId, string driver, string name, string desired, DateTimeOffset at);
    /// <summary>The wish made then is done or given up: forgotten - unless a newer one was made since, which stays.</summary>
    Task WishDone(Guid thingId, string driver, string name, DateTimeOffset madeAt);
    /// <summary>
    /// The columns a report and the rest of a session set (board, firmware,
    /// declaration, the wiring it runs, last seen - which never goes back) and
    /// only those, so a report never writes back a name the person changed meanwhile.
    /// </summary>
    Task SaveBoardSide(Thing thing);
    /// <summary>What a HELLO accepted says (chip, firmware, board, MAC, why it restarted, the wiring it runs) and its counters: written only by the HELLO, so a session that ends never sets them back.</summary>
    Task SaveHello(Thing thing);
    /// <summary>Its link ended then (Thing.LeftAt): written only when it is later than the one kept.</summary>
    Task SaveLeft(Guid thingId, DateTimeOffset at);
    /// <summary>These properties are gone (their device left the wiring), with their wishes; their readings stay until they are old.</summary>
    Task RemoveProperties(Guid thingId, IReadOnlyList<ThingProperty> gone);
    Task<ThingStats> Stats(DateTimeOffset now, TimeSpan online);
}

/// <summary>The history of numbers behind the graphs.</summary>
public interface IReadings
{
    Task Add(IReadOnlyList<Reading> readings);
    /// <summary>One property's readings since then, oldest first, at most limit (the newest of them).</summary>
    Task<IReadOnlyList<Reading>> Since(Guid thingId, string driver, string name, DateTimeOffset since, int limit);
    /// <summary>
    /// The controller's readings since from, counted by the store in even steps
    /// of stepSeconds (points of them, a reading later than the last step counts
    /// in the last): per property and step the average, the lowest, the highest
    /// and how many - a month of readings never leaves the database. Only that
    /// property when driver and name are given; a step with no reading is not there.
    /// </summary>
    Task<IReadOnlyList<ReadingStep>> Steps(Guid thingId, string? driver, string? name, DateTimeOffset from, double stepSeconds, int points);
    Task<int> RemoveBefore(DateTimeOffset cut);
}

public sealed record Mail(string To, string Subject, string Body);

public interface IMailer
{
    Task Send(Mail mail);
}

public interface IPasswordHasher
{
    /// <summary>The hash with its parameters, as stored: "pbkdf2-sha256$600000$salt$hash".</summary>
    Task<string> Hash(string password);
    /// <summary>Whether it matches, and whether it was made with weaker parameters than today's.</summary>
    Task<(bool Ok, bool NeedsRehash)> Verify(string password, string stored);
}

public interface ITotp
{
    byte[] NewSecret();
    /// <summary>The time step the code matches (now, or one step either side), or null.</summary>
    long? Match(byte[] secret, string code, DateTimeOffset now);
    string Base32(byte[] secret);
    string Uri(string issuer, string account, byte[] secret);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public interface IRandom
{
    byte[] Bytes(int count);
}

/// <summary>Whether the store answers now - for GET /health.</summary>
public interface IStoreHealth
{
    /// <summary>Null when it answers; otherwise what went wrong (for the server's log, never for the answer).</summary>
    Task<string?> Problem();
}

/// <summary>A controller's links (ThingLink): the record of when and how it was online.</summary>
public interface ILinks
{
    /// <summary>A new link; its Id is filled in.</summary>
    Task Add(ThingLink link);
    /// <summary>
    /// Writes the link while it is open in the store: an ended link is final, so
    /// a late copy (a session that lost the race to a new HELLO) cannot open it
    /// again. False when the link had ended already.
    /// </summary>
    Task<bool> Update(ThingLink link);
    /// <summary>The controller's link that has not ended, if it has one.</summary>
    Task<ThingLink?> OpenOf(Guid thingId);
    /// <summary>The controller's links that were open at some time after then, newest first, at most limit.</summary>
    Task<IReadOnlyList<ThingLink>> Since(Guid thingId, DateTimeOffset since, int limit);
    /// <summary>Every link still open ends at its last packet, for this reason (the server starting again) - how many.</summary>
    Task<int> EndAllOpen(string reason);
    /// <summary>Links that ended before then are erased (Boards:KeepLinksDays) - how many.</summary>
    Task<int> RemoveBefore(DateTimeOffset cut);
}

/// <summary>
/// A controller's secret, sealed for the database (AES-256-GCM under a key
/// from the pepper, the controller's id bound in): a copy of the database
/// opens no controller.
/// </summary>
public interface IBoardKeys
{
    byte[] Seal(Guid thingId, byte[] secret);
    /// <summary>The secret, or null when the box does not open (another server's pepper, another thing's box).</summary>
    byte[]? Open(Guid thingId, byte[] box);
}

/// <summary>A person's dashboards.</summary>
public interface IDashboards
{
    Task Add(Dashboard dashboard);
    Task<Dashboard?> ById(Guid id);
    /// <summary>A person's dashboards, by name.</summary>
    Task<IReadOnlyList<Dashboard>> ListOf(Guid ownerId);
    Task<int> CountOf(Guid ownerId);
    Task Update(Dashboard dashboard);
    /// <summary>The dashboard; the screens that showed it show the clock.</summary>
    Task Remove(Guid id);
    /// <summary>All of a person's (their account is deleted).</summary>
    Task RemoveAllOf(Guid ownerId);
}

/// <summary>What the displays show (Screen), by controller and display device.</summary>
public interface IScreens
{
    Task<IReadOnlyList<Screen>> Of(Guid thingId);
    Task<Screen?> Get(Guid thingId, string deviceId);
    /// <summary>Added or written over.</summary>
    Task Save(Screen screen);
    /// <summary>The screens of devices no longer in the controller's wiring.</summary>
    Task RemoveAllBut(Guid thingId, IReadOnlyList<string> deviceIds);
    /// <summary>How many displays show this dashboard.</summary>
    Task<int> Showing(Guid dashboardId);
}

/// <summary>
/// Draws the screens (Owlos.Render): a picture as the frame a display takes
/// (docs/PROTOCOL.md 8), and a frame as a PNG - the very picture the display
/// is sent - for the panel. Called from more than one thread at once.
/// </summary>
public interface IScreenPainter
{
    ScreenFrame Paint(ScreenPicture picture);
    byte[] Png(ScreenFrame frame);
}

/// <summary>The firmware the server built (FirmwareBuild): a record of each build, kept while its account is.</summary>
public interface IFirmwareBuilds
{
    Task Add(FirmwareBuild build);
    /// <summary>Written over.</summary>
    Task Save(FirmwareBuild build);
    Task<FirmwareBuild?> ById(Guid id);
    /// <summary>A controller's builds, newest first.</summary>
    Task<IReadOnlyList<FirmwareBuild>> Of(Guid thingId, int limit);
    /// <summary>The builds queued or running, everyone's, oldest first: the queue.</summary>
    Task<IReadOnlyList<FirmwareBuild>> Unfinished();
    /// <summary>The builds a person started since then that were compiled for them: one that took a firmware built before is free.</summary>
    Task<int> CountSince(Guid ownerId, DateTimeOffset since);
    /// <summary>The keys whose firmware is still wanted: of the builds started since then, queued or running, or among these builds.</summary>
    Task<IReadOnlySet<string>> KeysInUse(DateTimeOffset since, IReadOnlyCollection<Guid> builds);
    /// <summary>A person's builds, newest first.</summary>
    Task<IReadOnlyList<FirmwareBuild>> OfOwner(Guid ownerId);
    /// <summary>All of a person's (their account is deleted).</summary>
    Task RemoveAllOf(Guid ownerId);
    /// <summary>Of these keys, the ones a build has.</summary>
    Task<IReadOnlySet<string>> KeysNamed(IReadOnlyCollection<string> keys);
}

/// <summary>The firmware sent over the air (FirmwareUpdate): a row per update, which firmware went to which controller.</summary>
public interface IFirmwareUpdates
{
    Task Add(FirmwareUpdate update);
    /// <summary>Written over.</summary>
    Task Save(FirmwareUpdate update);
    /// <summary>A controller's last update; null when it had none.</summary>
    Task<FirmwareUpdate?> LastOf(Guid thingId);
    /// <summary>The builds of the updates waiting for their controller or going to it now: their firmware is still wanted.</summary>
    Task<IReadOnlyList<Guid>> Going();
    /// <summary>A person's updates, newest first.</summary>
    Task<IReadOnlyList<FirmwareUpdate>> OfOwner(Guid ownerId);
    /// <summary>All of a person's (their account is deleted).</summary>
    Task RemoveAllOf(Guid ownerId);
}

/// <summary>
/// Builds the OWLOS firmware with ESP-IDF (Infrastructure: firmware\BUILD.BAT, or build.sh, in a build
/// folder of the server's own per chip), and keeps what it built, by key, and what each build said, by
/// build. One build at a time: FirmwareQueue calls Build.
/// </summary>
public interface IFirmwareBuilder
{
    /// <summary>Null when the server can build; else why not, in words for the person.</summary>
    string? Unable();
    /// <summary>
    /// The inputs of a build for this chip with these screens (their C header, BuiltScreens.Header) as the
    /// sources stand now. The screens are kept under the key, for the build.
    /// </summary>
    FirmwareInputs Take(string chip, string screens);
    /// <summary>A waiting build's inputs as the sources stand now, with the screens it was asked with; null when they are not kept.</summary>
    FirmwareInputs? Again(FirmwareBuild build);
    /// <summary>The app's bytes of the firmware built with this key, or null when there is none.</summary>
    long? Kept(string key);
    /// <summary>Builds the build's key, saying every line in its log. Throws only when the server stops.</summary>
    Task<BuildOutcome> Build(FirmwareBuild build, CancellationToken stop);
    /// <summary>A line of the server's own in a build's log.</summary>
    void Say(Guid buildId, string line);
    /// <summary>A built firmware's file, manifest.json or one of its parts, as a path; null when it has no such file.</summary>
    string? FileOf(string key, string name);
    /// <summary>Such a file's bytes, whole (the app a firmware over the air sends); null when it has no such file.</summary>
    Task<byte[]?> Read(string key, string name);
    /// <summary>A build's log from that byte on: whole lines, at most max bytes of them.</summary>
    BuildLogPart Log(Guid buildId, long from, int max);
    /// <summary>
    /// What nobody wants any more goes: a built firmware and its screens, of a key not kept, last written before then, and the
    /// logs last written before then. How many went.
    /// </summary>
    int Forget(IReadOnlySet<string> keep, DateTimeOffset before);
    /// <summary>A deleted account's: the logs of these builds, and the firmware and the screens of these keys. How many went.</summary>
    int Wipe(IReadOnlyCollection<Guid> builds, IReadOnlyCollection<string> keys);
}
