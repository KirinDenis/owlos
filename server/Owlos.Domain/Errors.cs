namespace Owlos.Domain;

/// <summary>
/// The stable error codes of the API (README.md 5): `{error: "code", message}`.
/// A page and the console switch on the code, never on the words.
/// </summary>
public static class Errors
{
    public const string BadRequest = "bad_request";       // the body is not what the call takes
    public const string BadEmail = "bad_email";           // not the shape of an e-mail address
    public const string WeakPassword = "weak_password";   // short, the e-mail itself, or one of the commonest
    public const string BadName = "bad_name";             // a display name too long or with control characters
    public const string BadPassword = "bad_password";     // wrong e-mail or password (never which of the two)
    public const string Locked = "locked";                // too many wrong passwords for this account: wait
    public const string Blocked = "blocked";              // the account or the address is blocked
    public const string NotVerified = "not_verified";     // needs a verified e-mail first
    public const string TotpRequired = "totp_required";   // an admin signs in with a code from the authenticator too
    public const string BadTotp = "bad_totp";             // that code is wrong or already used
    public const string BadToken = "bad_token";           // a link that is wrong, used or too old
    public const string NotSignedIn = "not_signed_in";
    public const string NotFound = "not_found";
    public const string Forbidden = "forbidden";
    public const string Conflict = "conflict";            // e.g. an admin removing their own admin rights
    public const string RateLimited = "rate_limited";
    public const string BadOrigin = "bad_origin";         // a state-changing request from another site's page
    public const string TooBig = "too_big";
    public const string NoDatabase = "no_database";       // accounts are off: the server runs without PostgreSQL
    public const string WrongEmail = "wrong_email";       // the "old" address typed is not this account's (change of e-mail)
    public const string BadThingToken = "bad_thing_token"; // a thing's token that is no thing's (wrong, or replaced by a new one)
    public const string BadProperty = "bad_property";     // a driver or property id that is not a short word, or a report too big
    public const string BadValue = "bad_value";           // a value that is not of the property's type, or too long
    public const string ReadOnly = "read_only";           // a property the thing only reports: it cannot be set
    public const string TooMany = "too_many";             // more things than one person may have
    public const string BadWiring = "bad_wiring";         // a wiring the chip cannot run: a pin it has not, a pin twice, a missing pin
    public const string BadDashboard = "bad_dashboard";   // tiles off the grid or on top of each other, a value that is not there
    public const string NoKey = "no_key";                 // a thing made before the UDP protocol: it needs a new token first
    public const string NoBuilds = "no_builds";           // this server builds no firmware: its ESP-IDF or its sources are not set up
}
