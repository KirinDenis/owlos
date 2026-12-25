using Owlos.Domain;

namespace Owlos.Application;

// The way in (README.md 2, 5): one class a use case, each a request in and a
// result out. None of them ever says whether an e-mail has an account, and
// none keeps an address: what a person types becomes its key (EmailKeys) and
// the address lives only as long as this request - long enough for its mail.

public sealed record RegisterRequest(string? Email, string? Password, string? Name);

/// <summary>POST /api/auth/register: "check your mail" - whether or not the address had an account.</summary>
public sealed class Register
{
    private readonly Accounts _accounts;

    public Register(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<Done>> Handle(RegisterRequest r, Caller caller)
    {
        if (!EmailAddress.TryNormalize(r.Email, out string? email))
        {
            return Fails.BadEmail;
        }

        if (PasswordPolicy.Check(r.Password, email) is { } weak)
        {
            return Fails.Weak(weak);
        }

        if (!DisplayName.TryNormalize(r.Name, User.DefaultName, out string? name))
        {
            return Result<Done>.Fail(Errors.BadName, $"A name is {DisplayName.MaxLength} characters at most, letters and signs.");
        }

        byte[] key = _accounts.EmailKeys.Of(email);
        string hash = await _accounts.Hasher.Hash(r.Password!);   // always, so a known address answers as slowly as a new one
        User? existing = await _accounts.Users.ByEmailKey(key);
        if (existing is null)
        {
            User user = User.Register(_accounts.NewId(), key, name, hash, _accounts.Now);
            if (await _accounts.Users.Add(user))
            {
                await _accounts.Log(user.Id, Activity.Register, caller);
                if (await _accounts.Throttle.MayMail(key))
                {
                    string token = await _accounts.IssueToken(user.Id, TokenPurpose.VerifyEmail);
                    await _accounts.Mailer.Send(Mails.Verify(email, _accounts.Link("verify", token)));
                }

                return Done.Ok;
            }

            existing = await _accounts.Users.ByEmailKey(key);   // registered a moment ago by someone else
        }

        // The address has an account: the mail to what was typed says so, the asker hears "check your mail" as always.
        if (existing is { IsActive: true } && await _accounts.Throttle.MayMail(key))
        {
            string token = await _accounts.IssueToken(existing.Id, TokenPurpose.ResetPassword);
            await _accounts.Mailer.Send(Mails.AlreadyRegistered(email, _accounts.Link("reset", token)));
        }

        return Done.Ok;
    }
}

public sealed record TokenRequest(string? Token);

/// <summary>POST /api/auth/verify: a link from a mail - confirming the address, or a new address.</summary>
public sealed class VerifyEmail
{
    private readonly Accounts _accounts;

    public VerifyEmail(Accounts accounts)
    {
        _accounts = accounts;
    }

    private static readonly TokenPurpose[] Purposes = [TokenPurpose.VerifyEmail, TokenPurpose.ChangeEmail];

    public async Task<Result<Done>> Handle(TokenRequest r, Caller caller)
    {
        if (string.IsNullOrWhiteSpace(r.Token) || r.Token.Length > 100)
        {
            return Fails.BadToken;
        }

        OneTimeToken? t = await _accounts.Tokens.Take(Accounts.HashToken(r.Token.Trim()), Purposes, _accounts.Now);
        if (t is null)
        {
            return Fails.BadToken;
        }

        User? user = await _accounts.Users.ById(t.UserId);
        if (user is not { IsActive: true })
        {
            return Fails.BadToken;
        }

        if (t.Purpose == TokenPurpose.ChangeEmail)
        {
            if (t.NewEmailKey is not { Length: > 0 } newKey)
            {
                return Fails.BadToken;
            }

            User? taken = await _accounts.Users.ByEmailKey(newKey);
            if (taken is not null && taken.Id != user.Id)
            {
                return Fails.BadToken;
            }

            user.ChangeEmail(newKey);
            if (!await _accounts.Users.Update(user))
            {
                return Fails.BadToken;
            }

            await _accounts.Log(user.Id, Activity.EmailChanged, caller);
            return Done.Ok;
        }

        user.MarkVerified();
        await _accounts.Users.Update(user);
        await _accounts.Log(user.Id, Activity.Verify, caller);
        return Done.Ok;
    }
}

public sealed record LoginRequest(string? Email, string? Password, string? Totp);

public sealed record SignedIn(string Token, Session Session, User User);

/// <summary>
/// POST /api/auth/login, and the admin's sign-in (Admin = true: an admin
/// session, 30 minutes idle, 8 hours at most). A wrong e-mail and a wrong
/// password are the same answer; 5 of them in 15 minutes from one network
/// lock the e-mail there for 15, 50 from everywhere lock it everywhere
/// (LoginThrottle), the admin's sign-in counted apart. An admin account needs its TOTP code, here too - unless
/// Admin:RequireTotp=false (a developer's machine; the server warns loudly at start).
/// </summary>
public sealed class Login
{
    private readonly Accounts _accounts;

    public Login(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<SignedIn>> Handle(LoginRequest r, Caller caller, bool admin = false)
    {
        string password = r.Password ?? "";
        if (!_accounts.EmailKeys.TryOf(r.Email, out byte[]? emailKey) || password.Length > PasswordPolicy.MaxLength)
        {
            await _accounts.SpendTime(Accounts.Trim(password, PasswordPolicy.MaxLength));
            return Fails.BadPassword;
        }

        LockKeys keys = Accounts.LockKeys(emailKey, caller, admin);
        if (await _accounts.Throttle.Waiting(keys) is { } wait)
        {
            return Fails.Locked(wait);
        }

        User? user = await _accounts.Users.ByEmailKey(emailKey);
        bool ok = false;
        bool rehash = false;
        if (user?.PasswordHash is { } stored && user.State != UserState.Deleted)
        {
            (ok, rehash) = await _accounts.Hasher.Verify(password, stored);
        }
        else
        {
            await _accounts.SpendTime(password);
        }

        // An admin's sign-in is for admins only: anyone else is simply a wrong password there.
        if (ok && admin && user!.Role != Role.Admin)
        {
            ok = false;
        }

        if (!ok)
        {
            await _accounts.Log(user?.Id, Activity.LoginFailed, caller, admin ? "admin" : null);
            return await _accounts.Throttle.Fail(keys) is { } locked ? Fails.Locked(locked) : Fails.BadPassword;
        }

        if (user!.State == UserState.Blocked)
        {
            return Fails.Blocked;
        }

        if (user.Role == Role.Admin && _accounts.RequireTotp)
        {
            if (string.IsNullOrWhiteSpace(r.Totp))
            {
                return Fails.TotpRequired;
            }

            if (!await _accounts.CheckTotp(user.Id, r.Totp))
            {
                await _accounts.Log(user.Id, Activity.LoginFailed, caller, "totp");
                return await _accounts.Throttle.Fail(keys) is { } locked ? Fails.Locked(locked) : Fails.BadTotp;
            }
        }

        await _accounts.Throttle.Clear(keys);
        // Only the columns the sign-in changes: the row was read before the password's slow check, and an admin may have
        // blocked the account, or the person renamed it, since - a whole row written back would undo that.
        if (rehash)
        {
            string hash = await _accounts.Hasher.Hash(password);
            if (await _accounts.Users.ChangePasswordHash(user.Id, user.PasswordHash!, hash))
            {
                user.SetPassword(hash);
            }
        }

        if (user.Seen(_accounts.Now))
        {
            await _accounts.Users.MarkSeen(user.Id, user.LastSeen!.Value);
        }

        NewSession s = await _accounts.StartSession(user, admin ? SessionKind.Admin : SessionKind.User, caller);
        await _accounts.Log(user.Id, admin ? Activity.AdminLogin : Activity.Login, caller,
                    user.Role == Role.Admin && !_accounts.RequireTotp ? "without totp (RequireTotp=0)" : null);
        return Result<SignedIn>.Success(new SignedIn(s.Token, s.Session, user));
    }
}

public sealed record Authed(User User, Session Session, bool Refreshed);

/// <summary>
/// Who a session token belongs to, or "not signed in". Every use slides a
/// person's session on (written at most once a minute) and keeps last_seen.
/// A blocked or deleted account's session ends here.
/// </summary>
public sealed class Authenticate
{
    private readonly Accounts _accounts;

    public Authenticate(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<Authed>> Handle(string? token, SessionKind kind = SessionKind.User)
    {
        if (string.IsNullOrEmpty(token) || token.Length is < 20 or > 100)
        {
            return Fails.NotSignedIn;
        }

        Session? s = await _accounts.Sessions.ByTokenHash(Accounts.HashToken(token));
        DateTimeOffset now = _accounts.Now;
        if (s is null || s.Kind != kind)
        {
            return Fails.NotSignedIn;
        }

        if (!s.IsAlive(now))
        {
            await _accounts.Sessions.Remove(s.Id);
            return Fails.NotSignedIn;
        }

        User? user = await _accounts.Users.ById(s.UserId);
        if (user is not { IsActive: true } || (kind == SessionKind.Admin && user.Role != Role.Admin))
        {
            await _accounts.Sessions.Remove(s.Id);
            return Fails.NotSignedIn;
        }

        bool refreshed = false;
        if (now - s.LastUsed >= Session.TouchEvery)
        {
            s = s.Touch(now);
            await _accounts.Sessions.Update(s);
            refreshed = true;
        }

        if (user.Seen(now))
        {
            // last_seen alone: a whole row written back would undo a block or a rename made since it was read
            await _accounts.Users.MarkSeen(user.Id, now);
        }

        return Result<Authed>.Success(new Authed(user, s, refreshed));
    }
}

/// <summary>POST /api/auth/logout: this session ends.</summary>
public sealed class Logout
{
    private readonly Accounts _accounts;

    public Logout(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<Done>> Handle(string? token, Caller caller)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100)
        {
            return Done.Ok;
        }

        Session? s = await _accounts.Sessions.ByTokenHash(Accounts.HashToken(token));
        if (s is null)
        {
            return Done.Ok;
        }

        await _accounts.Sessions.Remove(s.Id);
        await _accounts.Log(s.UserId, Activity.Logout, caller);
        return Done.Ok;
    }
}

/// <summary>POST /api/auth/logout-all: every session of this account ends, this one too.</summary>
public sealed class LogoutAll
{
    private readonly Accounts _accounts;

    public LogoutAll(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<int>> Handle(Authed me, Caller caller)
    {
        int n = await _accounts.Sessions.RemoveAllOf(me.User.Id);
        await _accounts.Log(me.User.Id, Activity.LogoutAll, caller, n.ToString());
        return Result<int>.Success(n);
    }
}

public sealed record RecoverRequest(string? Email);

/// <summary>
/// POST /api/auth/recover: "send me a link" - the same answer whatever the
/// e-mail. The link goes to the address typed now; the account is found by its key.
/// </summary>
public sealed class Recover
{
    private readonly Accounts _accounts;

    public Recover(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<Done>> Handle(RecoverRequest r, Caller caller)
    {
        if (!EmailAddress.TryNormalize(r.Email, out string? email))
        {
            return Fails.BadEmail;
        }

        byte[] key = _accounts.EmailKeys.Of(email);
        User? user = await _accounts.Users.ByEmailKey(key);
        if (user is not { IsActive: true } || !await _accounts.Throttle.MayMail(key))
        {
            return Done.Ok;
        }

        string token = await _accounts.IssueToken(user.Id, TokenPurpose.ResetPassword);
        await _accounts.Mailer.Send(Mails.Reset(email, _accounts.Link("reset", token)));
        await _accounts.Log(user.Id, Activity.Recover, caller);
        return Done.Ok;
    }
}

public sealed record ResetRequest(string? Token, string? Password);

/// <summary>
/// POST /api/auth/reset: a new password from a recovery link. Every session
/// of the account ends; the link proved the mailbox, so the e-mail counts as
/// verified. No mail afterwards: the site has no address to write to.
/// </summary>
public sealed class ResetPassword
{
    private readonly Accounts _accounts;

    public ResetPassword(Accounts accounts)
    {
        _accounts = accounts;
    }

    private static readonly TokenPurpose[] Purposes = [TokenPurpose.ResetPassword];

    public async Task<Result<Done>> Handle(ResetRequest r, Caller caller)
    {
        if (string.IsNullOrWhiteSpace(r.Token) || r.Token.Length > 100)
        {
            return Fails.BadToken;
        }

        byte[] hash = Accounts.HashToken(r.Token.Trim());
        OneTimeToken? t = await _accounts.Tokens.Find(hash, Purposes, _accounts.Now);
        if (t is null)
        {
            return Fails.BadToken;
        }

        User? user = await _accounts.Users.ById(t.UserId);
        if (user is not { IsActive: true, EmailKey: { } emailKey })
        {
            return Fails.BadToken;
        }

        // The rule first, so a weak password does not use the link up.
        if (_accounts.CheckPassword(r.Password, user) is { } weak)
        {
            return Fails.Weak(weak);
        }

        if (await _accounts.Tokens.Take(hash, Purposes, _accounts.Now) is null)
        {
            return Fails.BadToken;
        }

        user.SetPassword(await _accounts.Hasher.Hash(r.Password!));
        user.MarkVerified();
        await _accounts.Users.Update(user);
        await _accounts.Sessions.RemoveAllOf(user.Id);
        await _accounts.Throttle.ClearAll(Accounts.LockKeys(emailKey, caller));
        await _accounts.Log(user.Id, Activity.PasswordReset, caller);
        return Done.Ok;
    }
}
