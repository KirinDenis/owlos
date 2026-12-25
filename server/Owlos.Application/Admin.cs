using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

// The admin's use cases (README.md 4). The server lets a request this far only
// with the admin key, from an allowed address, with an admin session; every
// action here is written to the activity log under the admin's id.

/// <summary>What the admin sees of an account: never an address - the site keeps none (README.md 2).</summary>
public sealed record UserRow(Guid Id, string Name, string State, bool Verified, string Role,
                             DateTimeOffset Created, DateTimeOffset? LastSeen, string? BlockReason);

public static class AdminViews
{
    public static UserRow Row(User u) => new(u.Id, u.Name, u.State.ToString().ToLowerInvariant(), u.EmailVerified,
                                             u.Role == Role.Admin ? "admin" : "user", u.Created, u.LastSeen, u.BlockReason);

    public static Task Log(Accounts a, Authed admin, Caller caller, string action, string? detail = null) =>
        a.Log(admin.User.Id, Activity.Admin(action), caller, detail);
}

/// <summary>
/// GET /admin/api/users?q=&amp;state=&amp;verified=&amp;active=7|30&amp;limit=&amp;offset=
/// A q with an @ is an address the admin typed: it is hashed and finds the
/// one account it belongs to (or none); any other q matches display names.
/// The typed address is not written anywhere - the log says only "by address".
/// </summary>
public sealed class ListUsers
{
    private readonly Accounts _accounts;

    public ListUsers(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<IReadOnlyList<UserRow>>> Handle(Authed admin, UserQuery q, Caller caller)
    {
        q = q with { Limit = Math.Clamp(q.Limit, 1, 500), Offset = Math.Max(0, q.Offset) };
        string? detail = q.Text;
        if (q.Text is { } text && text.Contains('@'))
        {
            if (!_accounts.EmailKeys.TryOf(text, out byte[]? key))
            {
                return Fails.BadEmail;
            }

            q = q with { Text = null, EmailKey = key };
            detail = "by address";
        }

        List<UserRow> list = (await _accounts.Users.Search(q, _accounts.Now)).Select(AdminViews.Row).ToList();
        await AdminViews.Log(_accounts, admin, caller, "users", detail);
        return Result<IReadOnlyList<UserRow>>.Success(list);
    }
}

public sealed record UserCardView(UserRow User, IReadOnlyList<Session> Sessions, IReadOnlyList<ActivityEvent> Activity);

/// <summary>GET /admin/api/users/{id}: one user - sessions, and when they came and what they did.</summary>
public sealed class UserCard
{
    private readonly Accounts _accounts;

    public UserCard(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<UserCardView>> Handle(Authed admin, Guid id, Caller caller)
    {
        User? u = await _accounts.Users.ById(id);
        if (u is null)
        {
            return Fails.NotFound;
        }

        List<Session> sessions = (await _accounts.Sessions.ListOf(id)).Select(s => s with { TokenHash = [] }).ToList();
        IReadOnlyList<ActivityEvent> activity = await _accounts.Activity.ListOf(id, 200);
        await AdminViews.Log(_accounts, admin, caller, "user", id.ToString());
        return Result<UserCardView>.Success(new UserCardView(AdminViews.Row(u), sessions, activity));
    }
}

public sealed record BlockRequest(string? Reason);

/// <summary>POST /admin/api/users/{id}/block {reason}: blocked, and every session ends.</summary>
public sealed class BlockUser
{
    private readonly Accounts _accounts;

    public BlockUser(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<UserRow>> Handle(Authed admin, Guid id, BlockRequest r, Caller caller)
    {
        string reason = (r.Reason ?? "").Trim();
        if (reason.Length is 0 or > 300)
        {
            return Fails.BadRequest("A block needs a reason, 300 characters at most.");
        }

        if (id == admin.User.Id)
        {
            return Result<UserRow>.Fail(Errors.Conflict, "An admin does not block themselves.");
        }

        User? u = await _accounts.Users.ById(id);
        if (u is null || u.State == UserState.Deleted)
        {
            return Fails.NotFound;
        }

        if (u.Block(reason))
        {
            await _accounts.Users.Update(u);
            await _accounts.Sessions.RemoveAllOf(id);
            await _accounts.Bans.Add(new Ban(_accounts.NewId(), BanKind.Account, id.ToString(), reason, 1, _accounts.Now, null, null));
            // Its controllers online now go too: a HELLO is refused from here on, a session already open would go on without this.
            foreach (Thing t in await _accounts.Things.ListOf(id))
            {
                _accounts.Live.Publish(new LiveEvent(LiveKind.Refused, id, t.Id, "", "", "", _accounts.Now));
            }
        }

        await AdminViews.Log(_accounts, admin, caller, "block", $"{id}: {reason}");
        return Result<UserRow>.Success(AdminViews.Row(u));
    }
}

/// <summary>POST /admin/api/users/{id}/unblock.</summary>
public sealed class UnblockUser
{
    private readonly Accounts _accounts;

    public UnblockUser(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<UserRow>> Handle(Authed admin, Guid id, Caller caller)
    {
        User? u = await _accounts.Users.ById(id);
        if (u is null || u.State == UserState.Deleted)
        {
            return Fails.NotFound;
        }

        if (u.Unblock())
        {
            await _accounts.Users.Update(u);
            await _accounts.Bans.LiftAllOf(BanKind.Account, id.ToString(), _accounts.Now);
        }

        await AdminViews.Log(_accounts, admin, caller, "unblock", id.ToString());
        return Result<UserRow>.Success(AdminViews.Row(u));
    }
}

/// <summary>POST /admin/api/users/{id}/end-sessions.</summary>
public sealed class EndUserSessions
{
    private readonly Accounts _accounts;

    public EndUserSessions(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<int>> Handle(Authed admin, Guid id, Caller caller)
    {
        if (await _accounts.Users.ById(id) is null)
        {
            return Fails.NotFound;
        }

        int n = await _accounts.Sessions.RemoveAllOf(id, except: id == admin.User.Id ? admin.Session.Id : null);
        await AdminViews.Log(_accounts, admin, caller, "end-sessions", $"{id}: {n}");
        return Result<int>.Success(n);
    }
}

/// <summary>POST /admin/api/users/{id}/verify.</summary>
public sealed class MarkVerified
{
    private readonly Accounts _accounts;

    public MarkVerified(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<UserRow>> Handle(Authed admin, Guid id, Caller caller)
    {
        User? u = await _accounts.Users.ById(id);
        if (u is null || u.State == UserState.Deleted)
        {
            return Fails.NotFound;
        }

        u.MarkVerified();
        await _accounts.Users.Update(u);
        await _accounts.Tokens.RemoveAllOf(id, TokenPurpose.VerifyEmail);
        await AdminViews.Log(_accounts, admin, caller, "verify", id.ToString());
        return Result<UserRow>.Success(AdminViews.Row(u));
    }
}

/// <summary>DELETE /admin/api/users/{id}: as the person's own "delete my account".</summary>
public sealed class AdminDeleteUser
{
    private readonly Accounts _accounts;
    private readonly AccountWipe _wipe;

    public AdminDeleteUser(Accounts accounts, AccountWipe wipe)
    {
        _accounts = accounts;
        _wipe = wipe;
    }

    public async Task<Result<Done>> Handle(Authed admin, Guid id, Caller caller)
    {
        User? u = await _accounts.Users.ById(id);
        if (u is null || u.State == UserState.Deleted)
        {
            return Fails.NotFound;
        }

        if (u.Role == Role.Admin)
        {
            return Result<Done>.Fail(Errors.Conflict, "Remove the admin rights first.");
        }

        await _wipe.Wipe(u);
        await AdminViews.Log(_accounts, admin, caller, "delete", id.ToString());
        return Done.Ok;
    }
}

public sealed record StatsView(UserStats Users, ThingStats Things, IReadOnlyList<DayCount> RegistrationsPerDay, IReadOnlyList<DayCount> SignInsPerDay);

/// <summary>GET /admin/api/stats: the accounts and the things.</summary>
public sealed class GetStats
{
    private readonly Accounts _accounts;
    private readonly ThingsOptions _things;

    public GetStats(Accounts accounts, IOptions<ThingsOptions> things)
    {
        _accounts = accounts;
        _things = things.Value;
    }

    public async Task<Result<StatsView>> Handle(Authed admin, int days, Caller caller)
    {
        DateTimeOffset since = _accounts.Now.AddDays(-Math.Clamp(days, 1, 366));
        UserStats users = await _accounts.Users.Stats(_accounts.Now);
        ThingStats things = await _accounts.Things.Stats(_accounts.Now, _things.Online);
        IReadOnlyList<DayCount> registrations = await _accounts.Activity.PerDay(Activity.Register, since);
        IReadOnlyList<DayCount> signIns = await _accounts.Activity.PerDay(Activity.Login, since);
        StatsView view = new StatsView(users, things, registrations, signIns);
        await AdminViews.Log(_accounts, admin, caller, "stats");
        return Result<StatsView>.Success(view);
    }
}

public sealed record ProtectionView(IReadOnlyList<Ban> Blocks, IReadOnlyList<IpGuard.CounterView> Counters, string Allow,
                                    IReadOnlyList<IpGuard.Event> Recent, IReadOnlyList<SignCount> Signs);

/// <summary>How often each bad sign came in the recent events, and from how many addresses.</summary>
public sealed record SignCount(string Sign, int Count, int Addresses);

/// <summary>
/// GET /admin/api/protection: blocked addresses and accounts (why, until),
/// the guard's counters, the last 100 counted signs (what was asked, by what)
/// and a count per sign over the last IpGuard.RecentKept.
/// </summary>
public sealed class GetProtection
{
    private readonly Accounts _accounts;
    private readonly IpGuard _guard;

    public GetProtection(Accounts accounts, IpGuard guard)
    {
        _accounts = accounts;
        _guard = guard;
    }

    public async Task<Result<ProtectionView>> Handle(Authed admin, Caller caller)
    {
        IReadOnlyList<IpGuard.Event> recent = _guard.Recent(IpGuard.RecentKept);
        List<SignCount> signs = recent.GroupBy(e => e.Sign).Select(g => new SignCount(g.Key, g.Count(), g.Select(e => e.Address).Distinct().Count()))
                          .OrderByDescending(s => s.Count).ToList();
        ProtectionView view = new ProtectionView(await _guard.Active(), _guard.Counters(), _guard.Allow.ToString(), recent.Take(100).ToList(), signs);
        await AdminViews.Log(_accounts, admin, caller, "protection");
        return Result<ProtectionView>.Success(view);
    }
}

public sealed record BlockAddressRequest(string? Address, int? Hours, string? Reason);

/// <summary>
/// POST /admin/api/protection/blocks {address, hours, reason}: an admin blocks
/// an address by hand - for some hours, or until lifted (hours 0). An address
/// of the guard's allow-list is refused (the guard never blocks those), and so
/// is the admin's own.
/// </summary>
public sealed class BlockAddress
{
    private readonly Accounts _accounts;
    private readonly IpGuard _guard;

    public BlockAddress(Accounts accounts, IpGuard guard)
    {
        _accounts = accounts;
        _guard = guard;
    }

    public const int MaxHours = 24 * 365;

    public async Task<Result<Ban>> Handle(Authed admin, BlockAddressRequest r, Caller caller)
    {
        if (!System.Net.IPAddress.TryParse((r.Address ?? "").Trim(), out System.Net.IPAddress? ip))
        {
            return Fails.BadRequest("That is not an address (a.b.c.d or an IPv6 address).");
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        string address = ip.ToString();
        string reason = (r.Reason ?? "").Trim();
        if (reason.Length is 0 or > 300)
        {
            return Fails.BadRequest("A block needs a reason, 300 characters at most.");
        }

        if (r.Hours is not { } hours || hours < 0 || hours > MaxHours)
        {
            return Fails.BadRequest($"Hours: 1 to {MaxHours}, or 0 for until lifted.");
        }

        if (_guard.Allow.Contains(address))
        {
            return Result<Ban>.Fail(Errors.Conflict, "That address is on the guard's allow-list: it is never blocked.");
        }

        if (Accounts.Network(address) == Accounts.Network(caller.Address))
        {
            return Result<Ban>.Fail(Errors.Conflict, "That is your own address, or one in your /64: an IPv6 address is blocked with its whole /64.");
        }

        Ban ban = await _guard.Block(address, hours == 0 ? null : TimeSpan.FromHours(hours), "by hand: " + reason);
        await AdminViews.Log(_accounts, admin, caller, "block-address", $"{address} {(hours == 0 ? "until lifted" : hours + " h")}");
        return Result<Ban>.Success(ban);
    }
}

/// <summary>DELETE /admin/api/protection/blocks/{id}: lift an address's block.</summary>
public sealed class LiftBlock
{
    private readonly Accounts _accounts;
    private readonly IpGuard _guard;

    public LiftBlock(Accounts accounts, IpGuard guard)
    {
        _accounts = accounts;
        _guard = guard;
    }

    public async Task<Result<Ban>> Handle(Authed admin, Guid id, Caller caller)
    {
        Ban? b = await _guard.Lift(id);
        if (b is null)
        {
            return Fails.NotFound;
        }

        await AdminViews.Log(_accounts, admin, caller, "lift", $"{b.Kind} {b.Target}");
        return Result<Ban>.Success(b);
    }
}

public sealed record AdminCredentials(Guid UserId, string Email, string? Password, string Secret, string Uri);

public sealed record MakeAdminRequest(string? Email, string? Totp);

/// <summary>
/// POST /admin/api/admins {email, totp}: another admin makes an admin of an
/// existing, verified account - with a fresh code from their own
/// authenticator. The new admin's TOTP secret is in the answer, once.
/// </summary>
public sealed class MakeAdmin
{
    private readonly Accounts _accounts;

    public MakeAdmin(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<AdminCredentials>> Handle(Authed admin, MakeAdminRequest r, Caller caller)
    {
        if (!await _accounts.CheckTotp(admin.User.Id, r.Totp))
        {
            return Fails.BadTotp;
        }

        if (!EmailAddress.TryNormalize(r.Email, out string? email))
        {
            return Fails.BadEmail;
        }

        User? u = await _accounts.Users.ByEmailKey(_accounts.EmailKeys.Of(email));
        if (u is not { IsActive: true, EmailVerified: true })
        {
            return Result<AdminCredentials>.Fail(Errors.NotFound, "No active, verified account has that e-mail.");
        }

        if (u.Role == Role.Admin)
        {
            return Result<AdminCredentials>.Fail(Errors.Conflict, "That account is an admin already.");
        }

        AdminCredentials creds = await CreateAdmin.Promote(_accounts, u, email, null);
        await AdminViews.Log(_accounts, admin, caller, "make-admin", u.Id.ToString());
        return Result<AdminCredentials>.Success(creds);
    }
}

public sealed record TotpRequest(string? Totp);

/// <summary>DELETE /admin/api/admins/{id} {totp}: only another admin removes an admin.</summary>
public sealed class RemoveAdmin
{
    private readonly Accounts _accounts;

    public RemoveAdmin(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<UserRow>> Handle(Authed admin, Guid id, TotpRequest r, Caller caller)
    {
        if (!await _accounts.CheckTotp(admin.User.Id, r.Totp))
        {
            return Fails.BadTotp;
        }

        if (id == admin.User.Id)
        {
            return Result<UserRow>.Fail(Errors.Conflict, "Another admin removes you; never yourself.");
        }

        User? u = await _accounts.Users.ById(id);
        if (u is null || u.Role != Role.Admin)
        {
            return Fails.NotFound;
        }

        u.MakeUser();
        await _accounts.Users.Update(u);
        await _accounts.AdminSecrets.Remove(id);
        await _accounts.Sessions.RemoveAllOf(id, kind: SessionKind.Admin);
        await AdminViews.Log(_accounts, admin, caller, "remove-admin", id.ToString());
        return Result<UserRow>.Success(AdminViews.Row(u));
    }
}

/// <summary>
/// The first admin, from the command line (`admin create &lt;email&gt;`): an
/// existing account is promoted; otherwise one is made, verified, with a
/// random password. The password (when made) and the TOTP secret are in the
/// result, to be printed once - never logged.
/// </summary>
public sealed class CreateAdmin
{
    private readonly Accounts _accounts;

    public CreateAdmin(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<AdminCredentials>> Handle(string? rawEmail)
    {
        if (!EmailAddress.TryNormalize(rawEmail, out string? email))
        {
            return Fails.BadEmail;
        }

        byte[] key = _accounts.EmailKeys.Of(email);
        User? u = await _accounts.Users.ByEmailKey(key);
        string? password = null;
        if (u is null)
        {
            password = Convert.ToBase64String(_accounts.Random.Bytes(15)).Replace('+', 'x').Replace('/', 'y');
            u = User.Register(_accounts.NewId(), key, "Admin", await _accounts.Hasher.Hash(password), _accounts.Now);
            u.MarkVerified();
            if (!await _accounts.Users.Add(u))
            {
                return Result<AdminCredentials>.Fail(Errors.Conflict, "That e-mail was taken a moment ago.");
            }

            await _accounts.Log(u.Id, Activity.Register, Caller.Cli, "admin create");
        }
        else if (!u.IsActive)
        {
            return Result<AdminCredentials>.Fail(Errors.Blocked, "That account is not active.");
        }
        else
        {
            u.MarkVerified();
        }

        AdminCredentials creds = await Promote(_accounts, u, email, password);
        await _accounts.Log(u.Id, Activity.Admin("create"), Caller.Cli, "command line");
        return Result<AdminCredentials>.Success(creds);
    }

    /// <summary>
    /// Admin rights and a new authenticator secret; the old admin sessions end.
    /// The address is the one typed for this call - shown once with the secret, kept nowhere.
    /// </summary>
    public static async Task<AdminCredentials> Promote(Accounts a, User u, string typedEmail, string? password)
    {
        u.MakeAdmin();
        await a.Users.Update(u);
        byte[] secret = a.Totp.NewSecret();
        await a.AdminSecrets.Set(u.Id, secret, a.Now);
        await a.Sessions.RemoveAllOf(u.Id, kind: SessionKind.Admin);
        return new AdminCredentials(u.Id, typedEmail, password, a.Totp.Base32(secret), a.Totp.Uri(Accounts.Issuer, typedEmail, secret));
    }
}

public sealed record AdminSessionRow(Guid Id, Guid AdminId, string Name, string Device, string? Address,
                                     DateTimeOffset Created, DateTimeOffset LastUsed, DateTimeOffset Expires, bool Current);

public sealed record AdminSignInRow(DateTimeOffset At, bool Ok, Guid? AdminId, string? Name, string? Address, string? Detail);

public sealed record AdminSessionsView(IReadOnlyList<AdminSessionRow> Sessions, IReadOnlyList<AdminSignInRow> SignIns);

/// <summary>
/// GET /admin/api/admin-sessions: who is in the admin now (every live admin
/// session: which admin, from where, with what, since when, last used) and
/// the last sign-ins to it, made and refused. The site keeps no address to
/// write a "someone signed in" mail to, so this list is the notice.
/// </summary>
public sealed class ListAdminSessions
{
    private readonly Accounts _accounts;

    public ListAdminSessions(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<AdminSessionsView>> Handle(Authed admin, Caller caller, int limit = 50)
    {
        Dictionary<Guid, string> names = new Dictionary<Guid, string>();
        async Task<string?> NameOf(Guid? id)
        {
            if (id is not { } i)
            {
                return null;
            }

            if (!names.TryGetValue(i, out string? n))
            {
                names[i] = n = (await _accounts.Users.ById(i))?.Name ?? "(gone)";
            }

            return n;
        }

        List<AdminSessionRow> sessions = new List<AdminSessionRow>();
        foreach (Session s in await _accounts.Sessions.LiveOfKind(SessionKind.Admin, _accounts.Now))
        {
            sessions.Add(new AdminSessionRow(s.Id, s.UserId, (await NameOf(s.UserId))!, s.Device, s.Address, s.Created, s.LastUsed, s.Expires,
                                             s.Id == admin.Session.Id));
        }

        List<AdminSignInRow> signIns = new List<AdminSignInRow>();
        foreach (ActivityEvent e in await _accounts.Activity.AdminSignIns(Math.Clamp(limit, 1, 200)))
        {
            signIns.Add(new AdminSignInRow(e.At, e.Kind == Activity.AdminLogin, e.UserId, await NameOf(e.UserId), e.Address,
                                           e.Kind == Activity.AdminLogin ? e.Detail : e.Detail == "totp" ? "wrong code" : "wrong password"));
        }

        await AdminViews.Log(_accounts, admin, caller, "admin-sessions");
        return Result<AdminSessionsView>.Success(new AdminSessionsView(sessions, signIns));
    }
}

/// <summary>DELETE /admin/api/admin-sessions/{id}: end an admin session - anyone's, one's own too (that is signing out).</summary>
public sealed class EndAdminSession
{
    private readonly Accounts _accounts;

    public EndAdminSession(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<Done>> Handle(Authed admin, Guid id, Caller caller)
    {
        Session? s = await _accounts.Sessions.ById(id);
        if (s is null || s.Kind != SessionKind.Admin)
        {
            return Fails.NotFound;
        }

        await _accounts.Sessions.Remove(id);
        await AdminViews.Log(_accounts, admin, caller, "end-admin-session", $"{s.UserId} {id}");
        return Done.Ok;
    }
}
