using Owlos.Domain;

namespace Owlos.Application;

// A signed-in person's own account (README.md 2, 5). Each takes the Authed
// the server found for the request's cookie. The account has no address to
// show: the site keeps only its key (README.md 2).

public sealed record MeView(Guid Id, string Name, bool Verified, string Role);

/// <summary>GET /api/me.</summary>
public sealed class GetMe
{
    public Result<MeView> Handle(Authed me) => Result<MeView>.Success(View(me.User));

    public static MeView View(User u) => new(u.Id, u.Name, u.EmailVerified, u.Role == Role.Admin ? "admin" : "user");
}

public sealed record UpdateMeRequest(string? Name);

/// <summary>PATCH /api/me {name?}.</summary>
public sealed class UpdateMe
{
    private readonly Accounts _accounts;

    public UpdateMe(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<MeView>> Handle(Authed me, UpdateMeRequest r, Caller caller)
    {
        User u = me.User;
        if (r.Name is not null)
        {
            if (!DisplayName.TryNormalize(r.Name, User.DefaultName, out string? name) || name.Length == 0)
            {
                return Result<MeView>.Fail(Errors.BadName, $"A name is 1 to {DisplayName.MaxLength} characters, letters and signs.");
            }

            if (name != u.Name)
            {
                u.Rename(name);
                await _accounts.Users.Update(u);
                await _accounts.Log(u.Id, Activity.Renamed, caller);
            }
        }

        return Result<MeView>.Success(GetMe.View(u));
    }
}

public sealed record ChangePasswordRequest(string? Old, string? New);

/// <summary>POST /api/me/password {old, new}: every other session ends; this one stays. No mail: there is no address to write to.</summary>
public sealed class ChangePassword
{
    private readonly Accounts _accounts;

    public ChangePassword(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<Done>> Handle(Authed me, ChangePasswordRequest r, Caller caller)
    {
        User u = me.User;
        if (u.PasswordHash is null || !_accounts.Hasher.Verify(r.Old ?? "", u.PasswordHash).Ok)
        {
            return Fails.WrongPassword;
        }

        if (_accounts.CheckPassword(r.New, u) is { } weak)
        {
            return Fails.Weak(weak);
        }

        u.SetPassword(_accounts.Hasher.Hash(r.New!));
        await _accounts.Users.Update(u);
        await _accounts.Sessions.RemoveAllOf(u.Id, except: me.Session.Id);
        await _accounts.Log(u.Id, Activity.PasswordChanged, caller);
        return Done.Ok;
    }
}

public sealed record ChangeEmailRequest(string? Old, string? Email, string? Password);

/// <summary>
/// POST /api/me/email {old, email, password}: the person types the address
/// they have now (it must hash to the account's key - the site cannot show
/// it to them) and the new one; a link goes to the new address, and the key
/// changes only when it is opened. "Check your mail" either way - the answer
/// never says the new address is someone's.
/// </summary>
public sealed class ChangeEmail
{
    private readonly Accounts _accounts;

    public ChangeEmail(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<Done>> Handle(Authed me, ChangeEmailRequest r, Caller caller)
    {
        User u = me.User;
        if (u.PasswordHash is null || !_accounts.Hasher.Verify(r.Password ?? "", u.PasswordHash).Ok)
        {
            return Fails.WrongPassword;
        }

        if (!_accounts.EmailKeys.TryOf(r.Old, out byte[]? oldKey) || !u.HasEmailKey(oldKey))
        {
            return Result<Done>.Fail(Errors.WrongEmail, "That is not the e-mail address of this account. Type the one you sign in with.");
        }

        if (!EmailAddress.TryNormalize(r.Email, out string? email))
        {
            return Fails.BadEmail;
        }

        byte[] newKey = _accounts.EmailKeys.Of(email);
        if (u.HasEmailKey(newKey))
        {
            return Done.Ok;
        }

        if (await _accounts.Users.ByEmailKey(newKey) is null)
        {
            string token = await _accounts.IssueToken(u.Id, TokenPurpose.ChangeEmail, newKey);
            await _accounts.Mailer.Send(Mails.ChangeEmail(email, _accounts.Link("verify", token)));
        }

        await _accounts.Log(u.Id, Activity.EmailChangeAsked, caller);
        return Done.Ok;
    }
}

public sealed record SessionView(Guid Id, string Device, DateTimeOffset Created, DateTimeOffset LastUsed, bool Current);

/// <summary>GET /api/me/sessions: where I am signed in.</summary>
public sealed class ListSessions
{
    private readonly Accounts _accounts;

    public ListSessions(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<IReadOnlyList<SessionView>>> Handle(Authed me)
    {
        DateTimeOffset now = _accounts.Now;
        List<SessionView> list = (await _accounts.Sessions.ListOf(me.User.Id))
            .Where(s => s.Kind == SessionKind.User && s.IsAlive(now))
            .OrderByDescending(s => s.LastUsed)
            .Select(s => new SessionView(s.Id, s.Device, s.Created, s.LastUsed, s.Id == me.Session.Id))
            .ToList();
        return Result<IReadOnlyList<SessionView>>.Success(list);
    }
}

/// <summary>DELETE /api/me/sessions/{id}: one of my sessions ends (only my own).</summary>
public sealed class EndSession
{
    private readonly Accounts _accounts;

    public EndSession(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<Done>> Handle(Authed me, Guid id, Caller caller)
    {
        Session? s = await _accounts.Sessions.ById(id);
        if (s is null || s.UserId != me.User.Id)
        {
            return Fails.NotFound;
        }

        await _accounts.Sessions.Remove(id);
        await _accounts.Log(me.User.Id, Activity.SessionEnded, caller);
        return Done.Ok;
    }
}

public sealed record ExportView(MeView Account, string Email, string EmailKey, DateTimeOffset Created, DateTimeOffset? LastSeen,
                                IReadOnlyList<SessionView> Sessions, IReadOnlyList<ActivityView> Activity);

public sealed record ActivityView(string Kind, DateTimeOffset At, string? Address, string? Detail);

/// <summary>GET /api/me/export: everything the site keeps about me, as JSON (GDPR) - and that the address is not kept.</summary>
public sealed class ExportData
{
    private readonly Accounts _accounts;

    public ExportData(Accounts accounts)
    {
        _accounts = accounts;
    }

    public const string EmailNotStored =
        "Not stored. OWLOS keeps only a key made from your address (HMAC-SHA256 with a secret of the server), " +
        "which recognises the address when you type it and cannot be turned back into it.";

    public async Task<Result<ExportView>> Handle(Authed me, Caller caller)
    {
        User u = me.User;
        List<SessionView> sessions = (await _accounts.Sessions.ListOf(u.Id))
            .Select(s => new SessionView(s.Id, s.Device, s.Created, s.LastUsed, s.Id == me.Session.Id)).ToList();
        List<ActivityView> activity = (await _accounts.Activity.ListOf(u.Id, 10_000)).Select(e => new ActivityView(e.Kind, e.At, e.Address, e.Detail)).ToList();
        await _accounts.Log(u.Id, Activity.Exported, caller);
        return Result<ExportView>.Success(new ExportView(GetMe.View(u), EmailNotStored, Convert.ToHexString(u.EmailKey ?? []).ToLowerInvariant(),
                                                         u.Created, u.LastSeen, sessions, activity));
    }
}

public sealed record DeleteAccountRequest(string? Password);

/// <summary>DELETE /api/me {password}: the account deleted - the personal data wiped, the activity anonymised.</summary>
public sealed class DeleteAccount
{
    private readonly Accounts _accounts;

    public DeleteAccount(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<Done>> Handle(Authed me, DeleteAccountRequest r, Caller caller)
    {
        User u = me.User;
        if (u.PasswordHash is null || !_accounts.Hasher.Verify(r.Password ?? "", u.PasswordHash).Ok)
        {
            return Fails.WrongPassword;
        }

        if (u.Role == Role.Admin)
        {
            return Result<Done>.Fail(Errors.Conflict, "An admin account is removed as an admin first, by another admin.");
        }

        await Wipe(_accounts, u);
        await _accounts.Activity.Add(new ActivityEvent(0, null, Activity.Deleted, _accounts.Now, null, null));
        return Done.Ok;
    }

    /// <summary>The deletion itself - shared with the admin's "delete".</summary>
    public static async Task Wipe(Accounts a, User u)
    {
        await a.Things.RemoveAllOf(u.Id);
        await a.Sessions.RemoveAllOf(u.Id);
        await a.Tokens.RemoveAllOf(u.Id);
        await a.AdminSecrets.Remove(u.Id);
        await a.Users.RemoveIdentities(u.Id);
        await a.Activity.Anonymise(u.Id);
        u.Delete();
        await a.Users.Update(u);
    }
}
