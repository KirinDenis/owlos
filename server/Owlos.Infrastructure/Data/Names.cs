using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>The enums as the database spells them (snake_case words, kept by CHECK constraints in OwlosDb).</summary>
internal static class Names
{
    public static string Of(Role r) => r == Role.Admin ? "admin" : "user";

    public static Role ToRole(string s) => s == "admin" ? Role.Admin : Role.User;

    public static string Of(UserState s) => s switch
    {
        UserState.Blocked => "blocked",
        UserState.Deleted => "deleted",
        _ => "active",
    };

    public static UserState ToState(string s) => s switch
    {
        "blocked" => UserState.Blocked,
        "deleted" => UserState.Deleted,
        _ => UserState.Active,
    };

    public static string Of(SessionKind k) => k == SessionKind.Admin ? "admin" : "user";

    public static SessionKind ToKind(string s) => s == "admin" ? SessionKind.Admin : SessionKind.User;

    public static string Of(TokenPurpose p) => p switch
    {
        TokenPurpose.ResetPassword => "reset_password",
        TokenPurpose.ChangeEmail => "change_email",
        _ => "verify_email",
    };

    public static TokenPurpose ToPurpose(string s) => s switch
    {
        "reset_password" => TokenPurpose.ResetPassword,
        "change_email" => TokenPurpose.ChangeEmail,
        _ => TokenPurpose.VerifyEmail,
    };

    public static string Of(BanKind k) => k == BanKind.Account ? "account" : "ip";

    public static BanKind ToBan(string s) => s == "account" ? BanKind.Account : BanKind.Ip;

    public static PropertyType ToType(string s) => PropertyValue.TryType(s, out PropertyType t) ? t : PropertyType.Text;

    public static PropertyAccess ToAccess(string s) => PropertyValue.TryAccess(s, out PropertyAccess a) ? a : PropertyAccess.Read;

    public static string Of(BuildState s) => FirmwareQueue.StateWord(s);

    public static string Of(UpdateState s) => UpdateView.StateWord(s);

    public static UpdateState ToUpdateState(string s) => s switch
    {
        "sending" => UpdateState.Sending,
        "written" => UpdateState.Written,
        "running" => UpdateState.Running,
        "went_back" => UpdateState.WentBack,
        "refused" => UpdateState.Refused,
        "failed" => UpdateState.Failed,
        _ => UpdateState.Waiting,
    };

    public static BuildState ToBuildState(string s) => s switch
    {
        "running" => BuildState.Running,
        "done" => BuildState.Done,
        "failed" => BuildState.Failed,
        _ => BuildState.Queued,
    };
}
