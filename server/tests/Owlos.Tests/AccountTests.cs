using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Tests;

public class RegisterTests
{
    [Fact]
    public async Task Register_makes_an_unverified_account_and_mails_a_link()
    {
        Harness h = new Harness();
        Result<Done> r = await h.Register("  Owner@Example.COM ");
        Assert.True(r.Ok);
        User? u = await h.UserOf("owner@example.com");
        Assert.NotNull(u);
        Assert.False(u.EmailVerified);
        Assert.Equal("Ada", u.Name);
        Assert.StartsWith("pbkdf2-sha256$1000$", u.PasswordHash);
        Assert.Single(h.Mail.Sent);
        Assert.Contains("http://site.test/account.html#verify=", h.Mail.Sent[0].Body);
        Assert.Equal(1, h.Tokens.Count);
    }

    [Theory]
    [InlineData("short1", Errors.WeakPassword)]
    [InlineData("owner@example.com", Errors.WeakPassword)]
    [InlineData("1234567890", Errors.WeakPassword)]
    [InlineData("aaaaaaaaaaaa", Errors.WeakPassword)]
    public async Task Register_refuses_weak_passwords(string password, string code)
    {
        Harness h = new Harness();
        Result<Done> r = await h.Register("owner@example.com", password);
        Assert.Equal(code, r.Error?.Code);
        Assert.Equal(0, h.Users.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-at-sign")]
    [InlineData("a@b")]
    [InlineData("two@@example.com")]
    [InlineData("sp ace@example.com")]
    public async Task Register_refuses_a_bad_email(string email)
    {
        Result<Done> r = await new Harness().Register(email);
        Assert.Equal(Errors.BadEmail, r.Error?.Code);
    }

    [Fact]
    public async Task Register_twice_answers_the_same_and_tells_only_the_owner()
    {
        Harness h = new Harness();
        Result<Done> first = await h.Register("owner@example.com");
        Result<Done> second = await h.Register("OWNER@example.com", "another long password", "Someone");
        Assert.Equal(first, second);                       // no enumeration: the same answer
        Assert.Equal(1, h.Users.Count);
        Assert.Equal(2, h.Mail.Sent.Count);
        Assert.Contains("already have an account", h.Mail.Sent[1].Subject);
        Assert.True((await h.Login("owner@example.com")).Ok);   // the first password still holds
    }
}

public class VerifyTests
{
    [Fact]
    public async Task The_link_verifies_once()
    {
        Harness h = new Harness();
        await h.Register("owner@example.com");
        string token = h.LastLink("owner@example.com", "verify");
        Assert.True((await new VerifyEmail(h.A).Handle(new TokenRequest(token), h.Caller)).Ok);
        Assert.True((await h.UserOf("owner@example.com"))!.EmailVerified);
        Assert.Equal(Errors.BadToken, (await new VerifyEmail(h.A).Handle(new TokenRequest(token), h.Caller)).Error?.Code);
    }

    [Fact]
    public async Task The_link_is_too_old_after_24_hours()
    {
        Harness h = new Harness();
        await h.Register("owner@example.com");
        string token = h.LastLink("owner@example.com", "verify");
        h.Clock.Advance(TimeSpan.FromHours(24) + TimeSpan.FromSeconds(1));
        Assert.Equal(Errors.BadToken, (await new VerifyEmail(h.A).Handle(new TokenRequest(token), h.Caller)).Error?.Code);
    }

    [Fact]
    public async Task A_wrong_token_is_refused()
    {
        Harness h = new Harness();
        Assert.Equal(Errors.BadToken, (await new VerifyEmail(h.A).Handle(new TokenRequest("nope-nope-nope-nope-nope"), h.Caller)).Error?.Code);
    }
}

public class LoginTests
{
    [Fact]
    public async Task Login_starts_a_session_that_authenticates()
    {
        Harness h = new Harness();
        (User user, string token) = await h.Person();
        Authed me = await h.Authed(token);
        Assert.Equal(user.Id, me.User.Id);
        Assert.True(new GetMe().Handle(me).Value!.Verified);
        Assert.Contains(h.Activity.All, e => e.Kind == Activity.Login && e.UserId == user.Id && e.Address == "203.0.113.5");
    }

    [Fact]
    public async Task An_unverified_person_may_sign_in_but_not_publish()
    {
        Harness h = new Harness();
        await h.Register("owner@example.com");
        Result<SignedIn> s = await h.Login("owner@example.com");
        Assert.True(s.Ok);
        Assert.False(s.Value!.User.CanEnrol);
    }

    [Fact]
    public async Task Unknown_email_and_wrong_password_answer_the_same()
    {
        Harness h = new Harness();
        await h.Person();
        Result<SignedIn> unknown = await h.Login("nobody@example.com");
        Result<SignedIn> wrong = await h.Login("owner@example.com", "wrong password here");
        Assert.Equal(Errors.BadPassword, unknown.Error?.Code);
        Assert.Equal(unknown.Error, wrong.Error);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_for_15_minutes()
    {
        Harness h = new Harness();
        await h.Person();
        for (int i = 1; i <= 4; i++)
        {
            Assert.Equal(Errors.BadPassword, (await h.Login("owner@example.com", "wrong password " + i)).Error?.Code);
        }

        Result<SignedIn> fifth = await h.Login("owner@example.com", "wrong password 5");
        Assert.Equal(Errors.Locked, fifth.Error?.Code);
        Assert.Equal(TimeSpan.FromMinutes(15), fifth.Error!.RetryAfter);
        Assert.Equal(Errors.Locked, (await h.Login("owner@example.com")).Error?.Code);   // even the right one waits
        h.Clock.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(1));
        Assert.True((await h.Login("owner@example.com")).Ok);
    }

    [Fact]
    public async Task Wrong_passwords_spread_over_more_than_15_minutes_do_not_lock()
    {
        Harness h = new Harness();
        await h.Person();
        for (int i = 0; i < 4; i++)
        {
            await h.Login("owner@example.com", "wrong password x");
        }

        h.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(Errors.BadPassword, (await h.Login("owner@example.com", "wrong password y")).Error?.Code);
    }

    [Fact]
    public async Task An_unknown_email_locks_as_well()
    {
        Harness h = new Harness();
        for (int i = 0; i < 4; i++)
        {
            await h.Login("ghost@example.com", "wrong password x");
        }

        Assert.Equal(Errors.Locked, (await h.Login("ghost@example.com", "wrong password x")).Error?.Code);
    }

    [Fact]
    public async Task A_session_slides_and_ends_after_30_idle_days()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        h.Clock.Advance(TimeSpan.FromDays(20));
        Assert.True((await h.Authed(token)).Refreshed);        // used: 30 days again from now
        h.Clock.Advance(TimeSpan.FromDays(20));
        await h.Authed(token);
        h.Clock.Advance(TimeSpan.FromDays(31));
        Assert.Equal(Errors.NotSignedIn, (await new Authenticate(h.A).Handle(token)).Error?.Code);
    }

    [Fact]
    public async Task Logout_ends_this_session_and_logout_all_every_one()
    {
        Harness h = new Harness();
        (User _, string t1) = await h.Person();
        string t2 = (await h.Login("owner@example.com")).Value!.Token;
        string t3 = (await h.Login("owner@example.com")).Value!.Token;
        await new Logout(h.A).Handle(t1, h.Caller);
        Assert.False((await new Authenticate(h.A).Handle(t1)).Ok);
        Assert.Equal(2, (await new LogoutAll(h.A).Handle(await h.Authed(t2), h.Caller)).Value);
        Assert.False((await new Authenticate(h.A).Handle(t2)).Ok);
        Assert.False((await new Authenticate(h.A).Handle(t3)).Ok);
    }
}

public class RecoverTests
{
    [Fact]
    public async Task Recover_answers_the_same_whatever_the_email()
    {
        Harness h = new Harness();
        await h.Person();
        Result<Done> known = await new Recover(h.A).Handle(new RecoverRequest("owner@example.com"), h.Caller);
        Result<Done> unknown = await new Recover(h.A).Handle(new RecoverRequest("nobody@example.com"), h.Caller);
        Assert.Equal(known, unknown);
        Assert.DoesNotContain(h.Mail.Sent, m => m.To == "nobody@example.com");
    }

    [Fact]
    public async Task Reset_sets_the_password_and_ends_every_session()
    {
        Harness h = new Harness();
        (User _, string t1) = await h.Person();
        string t2 = (await h.Login("owner@example.com")).Value!.Token;
        await new Recover(h.A).Handle(new RecoverRequest("owner@example.com"), h.Caller);
        string link = h.LastLink("owner@example.com", "reset");
        Result<Done> r = await new ResetPassword(h.A).Handle(new ResetRequest(link, "a brand new password"), h.Caller);
        Assert.True(r.Ok, r.Error?.Code);
        Assert.False((await new Authenticate(h.A).Handle(t1)).Ok);
        Assert.False((await new Authenticate(h.A).Handle(t2)).Ok);
        Assert.Equal(Errors.BadPassword, (await h.Login("owner@example.com")).Error?.Code);
        Assert.True((await h.Login("owner@example.com", "a brand new password")).Ok);
        Assert.Equal(Errors.BadToken, (await new ResetPassword(h.A).Handle(new ResetRequest(link, "yet another password"), h.Caller)).Error?.Code);
    }

    [Fact]
    public async Task A_weak_password_does_not_use_the_link_up()
    {
        Harness h = new Harness();
        await h.Person();
        await new Recover(h.A).Handle(new RecoverRequest("owner@example.com"), h.Caller);
        string link = h.LastLink("owner@example.com", "reset");
        Assert.Equal(Errors.WeakPassword, (await new ResetPassword(h.A).Handle(new ResetRequest(link, "short"), h.Caller)).Error?.Code);
        Assert.True((await new ResetPassword(h.A).Handle(new ResetRequest(link, "a brand new password"), h.Caller)).Ok);
    }

    [Fact]
    public async Task The_reset_link_works_for_30_minutes()
    {
        Harness h = new Harness();
        await h.Person();
        await new Recover(h.A).Handle(new RecoverRequest("owner@example.com"), h.Caller);
        string link = h.LastLink("owner@example.com", "reset");
        h.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Equal(Errors.BadToken, (await new ResetPassword(h.A).Handle(new ResetRequest(link, "a brand new password"), h.Caller)).Error?.Code);
    }
}

public class MeTests
{
    [Fact]
    public async Task Change_password_needs_the_old_one_and_ends_the_other_sessions()
    {
        Harness h = new Harness();
        (User _, string t1) = await h.Person();
        string t2 = (await h.Login("owner@example.com")).Value!.Token;
        Authed me = await h.Authed(t1);
        Assert.Equal(Errors.BadPassword, (await new ChangePassword(h.A).Handle(me, new ChangePasswordRequest("wrong", "a brand new password"), h.Caller)).Error?.Code);
        Assert.Equal(Errors.WeakPassword, (await new ChangePassword(h.A).Handle(me, new ChangePasswordRequest(Harness.Password, "short"), h.Caller)).Error?.Code);
        Assert.True((await new ChangePassword(h.A).Handle(me, new ChangePasswordRequest(Harness.Password, "a brand new password"), h.Caller)).Ok);
        Assert.True((await new Authenticate(h.A).Handle(t1)).Ok);      // this one stays
        Assert.False((await new Authenticate(h.A).Handle(t2)).Ok);     // the other ends
        Assert.True((await h.Login("owner@example.com", "a brand new password")).Ok);
    }

    [Fact]
    public async Task Change_email_happens_when_the_new_address_confirms()
    {
        Harness h = new Harness();
        (User _, string t) = await h.Person();
        Authed me = await h.Authed(t);
        Assert.True((await new ChangeEmail(h.A).Handle(me, new ChangeEmailRequest("owner@example.com", "new@example.com", Harness.Password), h.Caller)).Ok);
        Assert.Equal(h.Key("owner@example.com"), (await h.Users.ById(me.User.Id))!.EmailKey);
        string link = h.LastLink("new@example.com", "verify");
        Assert.True((await new VerifyEmail(h.A).Handle(new TokenRequest(link), h.Caller)).Ok);
        Assert.Equal(h.Key("new@example.com"), (await h.Users.ById(me.User.Id))!.EmailKey);
        Assert.True((await h.Login("new@example.com")).Ok);
    }

    [Fact]
    public async Task Change_email_to_someone_elses_address_says_check_your_mail_and_sends_nothing()
    {
        Harness h = new Harness();
        await h.Person("other@example.com");
        (User _, string t) = await h.Person();
        int before = h.Mail.Sent.Count;
        Result<Done> r = await new ChangeEmail(h.A).Handle(await h.Authed(t), new ChangeEmailRequest("owner@example.com", "other@example.com", Harness.Password), h.Caller);
        Assert.True(r.Ok);
        Assert.Equal(before, h.Mail.Sent.Count);
    }

    [Fact]
    public async Task Rename_sessions_and_end_one()
    {
        Harness h = new Harness();
        (User _, string t1) = await h.Person();
        string t2 = (await h.Login("owner@example.com")).Value!.Token;
        Authed me = await h.Authed(t1);
        Assert.Equal("Captain", (await new UpdateMe(h.A).Handle(me, new UpdateMeRequest("  Captain "), h.Caller)).Value!.Name);
        Assert.Equal(Errors.BadName, (await new UpdateMe(h.A).Handle(me, new UpdateMeRequest(new string('x', 41)), h.Caller)).Error?.Code);
        IReadOnlyList<SessionView> list = (await new ListSessions(h.A).Handle(me)).Value!;
        Assert.Equal(2, list.Count);
        SessionView other = list.Single(s => !s.Current);
        Assert.True((await new EndSession(h.A).Handle(me, other.Id, h.Caller)).Ok);
        Assert.False((await new Authenticate(h.A).Handle(t2)).Ok);
        Assert.Equal(Errors.NotFound, (await new EndSession(h.A).Handle(me, Guid.NewGuid(), h.Caller)).Error?.Code);
    }

    [Fact]
    public async Task Export_has_the_account_sessions_and_activity()
    {
        Harness h = new Harness();
        (User _, string t) = await h.Person();
        ExportView x = (await h.ExportData().Handle(await h.Authed(t), h.Caller)).Value!;
        Assert.Equal(ExportData.EmailNotStored, x.Email);
        Assert.Equal(Convert.ToHexString(h.Key("owner@example.com")).ToLowerInvariant(), x.EmailKey);
        Assert.Single(x.Sessions);
        Assert.Contains(x.Activity, e => e.Kind == Activity.Register);
        Assert.Contains(x.Activity, e => e.Kind == Activity.Verify);
    }

    [Fact]
    public async Task Delete_wipes_the_account_and_anonymises_its_activity()
    {
        Harness h = new Harness();
        (User user, string t) = await h.Person();
        Authed me = await h.Authed(t);
        Assert.Equal(Errors.BadPassword, (await h.DeleteAccount().Handle(me, new DeleteAccountRequest("wrong"), h.Caller)).Error?.Code);
        Assert.True((await h.DeleteAccount().Handle(me, new DeleteAccountRequest(Harness.Password), h.Caller)).Ok);
        User u = (await h.Users.ById(user.Id))!;
        Assert.Equal(UserState.Deleted, u.State);
        Assert.Null(u.EmailKey);
        Assert.Equal("", u.Name);
        Assert.Null(u.PasswordHash);
        Assert.Empty(await h.Sessions.ListOf(user.Id));
        Assert.DoesNotContain(h.Activity.All, e => e.UserId == user.Id);
        Assert.All(h.Activity.All.Where(e => e.UserId is null && e.Kind == Activity.Register), e => Assert.Null(e.Address));
        Assert.False((await new Authenticate(h.A).Handle(t)).Ok);
        Assert.Equal(Errors.BadPassword, (await h.Login("owner@example.com")).Error?.Code);
        Assert.True((await h.Register("owner@example.com")).Ok);     // the address is free again
        Assert.NotEqual(user.Id, (await h.UserOf("owner@example.com"))!.Id);
    }
}

public class AdminTests
{
    [Fact]
    public async Task An_admin_signs_in_only_with_a_fresh_totp_code()
    {
        Harness h = new Harness();
        AdminCredentials c = (await new CreateAdmin(h.A).Handle("admin@example.com")).Value!;
        Assert.StartsWith("otpauth://totp/OWLOS:admin%40example.com?secret=", c.Uri);
        byte[] secret = Infrastructure.Totp.FromBase32(c.Secret);
        Assert.Equal(Errors.TotpRequired, (await h.Login("admin@example.com", c.Password!, admin: true)).Error?.Code);
        Assert.Equal(Errors.BadTotp, (await h.Login("admin@example.com", c.Password!, "000000", admin: true)).Error?.Code);
        string code = h.Code(secret);
        Result<SignedIn> s = await h.Login("admin@example.com", c.Password!, code, admin: true);
        Assert.True(s.Ok, s.Error?.Code);
        Assert.Equal(SessionKind.Admin, s.Value!.Session.Kind);
        Assert.Equal(Errors.BadTotp, (await h.Login("admin@example.com", c.Password!, code, admin: true)).Error?.Code);   // no replay
        // The normal sign-in of an admin account wants the code too.
        Assert.Equal(Errors.TotpRequired, (await h.Login("admin@example.com", c.Password!)).Error?.Code);
    }

    [Fact]
    public async Task A_person_is_a_wrong_password_at_the_admin_sign_in()
    {
        Harness h = new Harness();
        await h.Person();
        Assert.Equal(Errors.BadPassword, (await h.Login("owner@example.com", admin: true)).Error?.Code);
    }

    [Fact]
    public async Task An_admin_session_ends_after_30_idle_minutes_and_8_hours_at_most()
    {
        Harness h = new Harness();
        (Authed admin, byte[] _) = await h.Admin();
        Error? token = (await h.Login("admin@example.com", "x", admin: true)).Error;   // keep the throttle honest
        Assert.NotNull(token);
        Session s = admin.Session;
        Assert.True(s.IsAlive(h.Clock.UtcNow + TimeSpan.FromMinutes(29)));
        Assert.False(s.IsAlive(h.Clock.UtcNow + TimeSpan.FromMinutes(31)));
        Session busy = s;
        for (int i = 0; i < 16; i++)
        {
            busy = busy.Touch(h.Clock.UtcNow + TimeSpan.FromMinutes(25 * (i + 1)));
        }

        Assert.False(busy.IsAlive(h.Clock.UtcNow + TimeSpan.FromHours(8) + TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task Block_ends_sessions_and_refuses_sign_in_until_unblocked()
    {
        Harness h = new Harness();
        (Authed admin, byte[] _) = await h.Admin();
        (User user, string t) = await h.Person();
        Assert.Equal(Errors.BadRequest, (await new BlockUser(h.A).Handle(admin, user.Id, new BlockRequest(""), h.Caller)).Error?.Code);
        Assert.True((await new BlockUser(h.A).Handle(admin, user.Id, new BlockRequest("spam"), h.Caller)).Ok);
        Assert.False((await new Authenticate(h.A).Handle(t)).Ok);
        Assert.Equal(Errors.Blocked, (await h.Login("owner@example.com")).Error?.Code);
        Assert.Single(await h.Bans.Active(h.Clock.UtcNow, BanKind.Account));
        Assert.True((await new UnblockUser(h.A).Handle(admin, user.Id, h.Caller)).Ok);
        Assert.Empty(await h.Bans.Active(h.Clock.UtcNow, BanKind.Account));
        Assert.True((await h.Login("owner@example.com")).Ok);
        Assert.Contains(h.Activity.All, e => e.Kind == "admin:block" && e.UserId == admin.User.Id);
        Assert.Contains(h.Activity.All, e => e.Kind == "admin:unblock" && e.UserId == admin.User.Id);
        Assert.Equal(Errors.Conflict, (await new BlockUser(h.A).Handle(admin, admin.User.Id, new BlockRequest("me"), h.Caller)).Error?.Code);
    }

    [Fact]
    public async Task A_sign_in_does_not_undo_a_block_made_while_it_checked_the_password()
    {
        MeanwhileHasher hasher = new MeanwhileHasher();
        Harness h = new Harness(hasher: hasher);
        (Authed admin, byte[] _) = await h.Admin();
        (User user, string _) = await h.Person();
        h.Clock.Advance(TimeSpan.FromMinutes(5));                                  // its last_seen is due again
        hasher.Meanwhile = () => Assert.True(new BlockUser(h.A).Handle(admin, user.Id, new BlockRequest("spam"), h.Caller).GetAwaiter().GetResult().Ok);
        await h.Login("owner@example.com");
        User after = (await h.Users.ById(user.Id))!;
        Assert.Equal(UserState.Blocked, after.State);
        Assert.Equal(h.Clock.UtcNow, after.LastSeen);
    }

    /// <summary>The tests' hasher, and something another request does while it checks a password.</summary>
    private sealed class MeanwhileHasher : IPasswordHasher
    {
        private readonly IPasswordHasher _real = Harness.FastHasher();

        public Action? Meanwhile { get; set; }

        public Task<string> Hash(string password) => _real.Hash(password);

        public Task<(bool Ok, bool NeedsRehash)> Verify(string password, string stored)
        {
            Action? meanwhile = Meanwhile;
            Meanwhile = null;
            meanwhile?.Invoke();
            return _real.Verify(password, stored);
        }
    }

    [Fact]
    public async Task List_card_stats_verify_delete()
    {
        Harness h = new Harness();
        (Authed admin, byte[] _) = await h.Admin();
        await h.Person();
        await h.Register("fresh@example.com");
        IReadOnlyList<UserRow> all = (await new ListUsers(h.A).Handle(admin, new UserQuery(), h.Caller)).Value!;
        Assert.Equal(3, all.Count);
        IReadOnlyList<UserRow> unverified = (await new ListUsers(h.A).Handle(admin, new UserQuery(Verified: false), h.Caller)).Value!;
        Assert.Equal((await h.UserOf("fresh@example.com"))!.Id, Assert.Single(unverified).Id);
        IReadOnlyList<UserRow> found = (await new ListUsers(h.A).Handle(admin, new UserQuery(" OWNER@example.com "), h.Caller)).Value!;
        Assert.Single(found);
        UserCardView card = (await new UserCard(h.A).Handle(admin, found[0].Id, h.Caller)).Value!;
        Assert.Single(card.Sessions);
        Assert.All(card.Sessions, s => Assert.Empty(s.TokenHash));
        StatsView stats = (await new GetStats(h.A, h.ThingsOptions).Handle(admin, 30, h.Caller)).Value!;
        Assert.Equal(3, stats.Users.Total);
        Assert.Equal(2, stats.Users.Verified);
        Assert.Equal(1, stats.Users.Admins);
        Assert.Equal(3, Assert.Single(stats.RegistrationsPerDay).Count);
        Guid fresh = unverified[0].Id;
        Assert.True((await new MarkVerified(h.A).Handle(admin, fresh, h.Caller)).Value!.Verified);
        Assert.True((await h.AdminDeleteUser().Handle(admin, fresh, h.Caller)).Ok);
        Assert.Equal(UserState.Deleted, (await h.Users.ById(fresh))!.State);
        Assert.Equal(Errors.Conflict, (await h.AdminDeleteUser().Handle(admin, admin.User.Id, h.Caller)).Error?.Code);
    }

    [Fact]
    public async Task Make_and_remove_an_admin_need_a_fresh_code_and_another_admin()
    {
        Harness h = new Harness();
        (Authed admin, byte[] secret) = await h.Admin();
        (User user, string _) = await h.Person();
        // The sign-in used this step's code: the same code is refused, the next step's works.
        Assert.Equal(Errors.BadTotp, (await new MakeAdmin(h.A).Handle(admin, new MakeAdminRequest("owner@example.com", h.Code(secret)), h.Caller)).Error?.Code);
        h.Clock.Advance(TimeSpan.FromSeconds(30));
        Result<AdminCredentials> made = await new MakeAdmin(h.A).Handle(admin, new MakeAdminRequest("owner@example.com", h.Code(secret)), h.Caller);
        Assert.True(made.Ok, made.Error?.Code);
        Assert.Equal(Role.Admin, (await h.Users.ById(user.Id))!.Role);
        h.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(Errors.Conflict, (await new RemoveAdmin(h.A).Handle(admin, admin.User.Id, new TotpRequest(h.Code(secret)), h.Caller)).Error?.Code);
        h.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True((await new RemoveAdmin(h.A).Handle(admin, user.Id, new TotpRequest(h.Code(secret)), h.Caller)).Ok);
        Assert.Equal(Role.User, (await h.Users.ById(user.Id))!.Role);
        Assert.Null(await h.Secrets.Get(user.Id));
    }
}

public class CleanUpTests
{
    [Fact]
    public async Task Clean_up_takes_ended_sessions_old_links_old_counts_and_old_readings()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        ThingWithToken t = await h.Enrol(await h.Authed(token));
        Assert.True((await h.Report(t.Token, new ReportedProperty("bme280", "temperature", "float", "read", "C", "21.5"))).Ok);
        await h.Register("later@example.com");                                 // a verify link waits
        await h.Login("ghost@example.com", "wrong password x");                // a lockout count: from this network, and from everywhere
        h.Clock.Advance(TimeSpan.FromDays(91));
        CleanedUp done = await Make(h).Handle();
        Assert.True(done.Sessions >= 1, $"{done.Sessions} sessions");
        Assert.True(done.Links >= 1, $"{done.Links} links");
        Assert.True(done.Addresses >= 1, $"{done.Addresses} addresses");
        Assert.Equal(4, done.Locks);                                           // the two lockout counts, and the mail counts of the two addresses
        Assert.Equal(1, done.Readings);                                        // older than Things:KeepReadingsDays (90)
        Assert.Equal(0, h.Readings.Count);
    }

    [Fact]
    public async Task Clean_up_forgets_old_activity_ended_blocks_and_accounts_never_confirmed()
    {
        Harness h = new Harness();
        (User person, string _) = await h.Person();
        await h.Register("later@example.com");                                 // never confirmed
        DateTimeOffset start = h.Clock.UtcNow;
        await h.Bans.Add(new Ban(Guid.NewGuid(), BanKind.Ip, "198.51.100.9", "test", 1, start, start.AddMinutes(15), null));
        await h.Bans.Add(new Ban(Guid.NewGuid(), BanKind.Ip, "198.51.100.10", "by hand", 0, start, null, null));
        h.Clock.Advance(TimeSpan.FromDays(31));
        CleanedUp month = await Make(h).Handle();
        Assert.Equal(1, month.Bans);                                           // ended, past Guard:MemoryDays (30); the one until lifted stays
        Assert.Single(await h.Bans.Active(h.Clock.UtcNow));
        Assert.Equal(1, month.Unverified);                                     // past Accounts:UnverifiedDays (7)
        Assert.Null(await h.Users.ByEmailKey(h.A.EmailKeys.Of("later@example.com")));
        Assert.Equal(UserState.Active, (await h.Users.ById(person.Id))!.State);  // a confirmed account stays
        Assert.Equal(0, month.Activity);
        h.Clock.Advance(TimeSpan.FromDays(335));
        CleanedUp year = await Make(h).Handle();
        Assert.True(year.Activity >= 2, $"{year.Activity} events");           // past Privacy:KeepActivityDays (365)
        Assert.Empty(await h.A.Activity.ListOf(person.Id, 100));
    }

    [Fact]
    public async Task A_step_that_fails_leaves_the_others_to_run()
    {
        Harness h = new Harness();
        (User _, string token) = await h.Person();
        ThingWithToken t = await h.Enrol(await h.Authed(token));
        ThingLink online = ThingLink.Open(t.Thing.Id, h.Clock.UtcNow, 1, false, "power-on", "owlos 2.0.0", null);
        online.End(h.Clock.UtcNow, LinkEnd.Silent);
        await h.Links.Add(online);
        h.Clock.Advance(TimeSpan.FromDays(366));                               // past Boards:KeepLinksDays (365)
        ListLogger<CleanUp> log = new ListLogger<CleanUp>();
        CleanUp cleanUp = new CleanUp(h.A, h.AccountWipe(), new BrokenReadings(), h.Links, Options.Create(new PrivacyOptions()),
                                      Options.Create(new AccountsOptions()), Options.Create(new GuardOptions()), h.ThingsOptions, h.BoardsOptions, log);
        CleanedUp done = await cleanUp.Handle();
        Assert.True(done.Sessions >= 1, $"{done.Sessions} sessions");          // before the readings
        Assert.True(done.Online >= 1, $"{done.Online} online records");        // after them
        Assert.Single(log.Lines);
        Assert.Contains("old readings", log.Lines[0]);
    }

    private static CleanUp Make(Harness h) =>
        new CleanUp(h.A, h.AccountWipe(), h.Readings, h.Links, Options.Create(new PrivacyOptions { KeepDays = 30 }), Options.Create(new AccountsOptions()),
                    Options.Create(new GuardOptions()), h.ThingsOptions, h.BoardsOptions, NullLogger<CleanUp>.Instance);

    /// <summary>A store of readings whose purge fails, as a database that times out would.</summary>
    private sealed class BrokenReadings : IReadings
    {
        public Task Add(IReadOnlyList<Reading> readings) => Task.CompletedTask;
        public Task<IReadOnlyList<Reading>> Since(Guid thingId, string driver, string name, DateTimeOffset since, int limit) =>
            Task.FromResult<IReadOnlyList<Reading>>(Array.Empty<Reading>());
        public Task<IReadOnlyList<ReadingStep>> Steps(Guid thingId, string? driver, string? name, DateTimeOffset from, double stepSeconds, int points) =>
            Task.FromResult<IReadOnlyList<ReadingStep>>(Array.Empty<ReadingStep>());
        public Task<int> RemoveBefore(DateTimeOffset cut) => throw new TimeoutException("the purge took too long");
    }
}

public class MailLimitTests
{
    [Fact]
    public async Task One_address_gets_five_mails_a_day_at_most_whoever_asks()
    {
        Harness h = new Harness();
        for (int i = 0; i < 7; i++)
        {
            Assert.True((await h.Register("target@example.com", name: "Visit spam.example")).Ok);   // the asker hears the same each time
        }

        Assert.Equal(LoginThrottle.MailsPerDay, h.Mail.Sent.Count(m => m.To == "target@example.com"));
        Assert.DoesNotContain("spam", h.Mail.Sent[0].Body);                    // the mail carries nothing the asker typed
        h.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        Assert.True((await h.Register("target@example.com")).Ok);
        Assert.Equal(LoginThrottle.MailsPerDay + 1, h.Mail.Sent.Count(m => m.To == "target@example.com"));
    }
}
