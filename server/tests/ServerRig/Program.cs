// ServerRig: the whole OWLOS server against a real PostgreSQL (README.md 8).
//
//   dotnet run --project tests\ServerRig    PostgreSQL: OWLOS_DB, or the server's development
//                                           Db:Connection (user-secrets) with Database=owlos_test
//                                           (never the site's own database)
//
// It builds the server, empties the test database (only OWLOS's own tables),
// makes a run folder data\rig\<time>\ (mail goes there too), starts the server on
// a free port in the environment "Rig" with every setting of its own given as
// environment variables (Section__Key - nothing of the developer's settings or
// secrets reaches it), runs every check - people, the admin, and a board that
// reports like the firmware does - prints PASS/FAIL per check, and stops the one
// server process it started, nothing else. Exit code 0 = all passed, 1 = a check
// failed, 2 = no database reachable (not run).

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;
using Owlos.FakeBoard;
using Owlos.Infrastructure;
using Owlos.Infrastructure.Data;
using Owlos.Protocol;
using Owlos.Render;

// The server's folder: two folders above this source file, as the compiler wrote its path in - nothing searched for.
string root = ServerRoot();

// -- the database -----------------------------------------------------------
string connection;
string? fromEnvironment = Environment.GetEnvironmentVariable("OWLOS_DB");
if (!string.IsNullOrEmpty(fromEnvironment))
{
    connection = fromEnvironment;
}
else
{
    string? fromSecrets = DevelopmentSecret("Db:Connection");
    if (string.IsNullOrEmpty(fromSecrets))
    {
        Console.WriteLine("no database reachable - not run (no OWLOS_DB and no Db:Connection in the development user-secrets: DB.BAT start)");
        return 2;
    }

    connection = new NpgsqlConnectionStringBuilder(fromSecrets) { Database = "owlos_test" }.ConnectionString;
}

NpgsqlConnectionStringBuilder where = new NpgsqlConnectionStringBuilder(connection);
if (where.Database == "owlos")
{
    Console.WriteLine("not run: the rig empties its database, and owlos is the site's own - give it owlos_test");
    return 2;
}

string? why = await DatabaseProbe.Problem(connection);
if (why is not null)
{
    Console.WriteLine($"no database reachable - not run ({why})");
    return 2;
}

Console.WriteLine($"database: {where.Host}:{where.Port}/{where.Database} (emptied first: OWLOS's tables only)");
await using (NpgsqlConnection c = new NpgsqlConnection(connection))
{
    await c.OpenAsync();
    await using NpgsqlCommand drop = new NpgsqlCommand(
        "DROP TABLE IF EXISTS firmware_updates, firmware_builds, screens, dashboards, thing_links, readings, thing_properties, things, login_locks, admin_totp, activity, bans, tokens, sessions, identities, users, " +
        "\"__EFMigrationsHistory\" CASCADE", c);
    await drop.ExecuteNonQueryAsync();
}

// -- build, the run folder, the settings -----------------------------------
string run = Path.Combine(root, "data", "rig", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
Directory.CreateDirectory(run);
Console.WriteLine($"run folder: {run}");
Process build = Process.Start(new ProcessStartInfo("dotnet", $"build \"{Path.Combine(root, "Owlos.Server")}\" -c Release -nologo -v q")
{ RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
string buildOut = await build.StandardOutput.ReadToEndAsync();
await build.WaitForExitAsync();
string dll = Path.Combine(root, "Owlos.Server", "bin", "Release", "net9.0", "Owlos.Server.dll");
if (build.ExitCode != 0 || !File.Exists(dll) || new FileInfo(dll).Length == 0)
{
    Console.WriteLine("FAIL  build of the server\n" + buildOut);
    return 1;
}

int port = FreePort();
// The controllers' UDP gateway on a free port of its own, PINGs as often as the gateway allows.
int udpPort = FreeUdpPort();
string site = $"http://localhost:{port}";
string adminKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
// A pepper of this run only: a fresh test database, a fresh key.
string pepper = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
// The server's settings for this run, as environment variables (Section__Key over appsettings.json).
Dictionary<string, string> config = new Dictionary<string, string>
{
    // "Urls" (not ASPNETCORE_URLS): an app setting, over appsettings.json's own Urls.
    ["Urls"] = site,
    ["Db__Connection"] = connection,
    ["Data__Dir"] = run,
    ["Mail__Mode"] = "log",
    ["Site__Url"] = site,
    ["Site__Web"] = Path.Combine(root, "web"),
    ["Admin__Key"] = adminKey,
    ["Admin__Allow__0"] = "127.0.0.1",
    ["Admin__Allow__1"] = "::1",
    ["Net__Proxies__0"] = "127.0.0.1",
    ["Net__Proxies__1"] = "::1",
    ["Accounts__Iterations"] = "100000",
    ["Accounts__Pepper"] = pepper,
    // One reading every 2 s goes into the history (60 s in appsettings.json): the rig sees the throttle in seconds.
    ["Things__ReadingEverySeconds"] = "2",
    // and a day that holds that pace: Things:ReadingsPerDay (30 000 in appsettings.json) would hold one number every 2 s,
    // so a thing of more would keep each less often (README.md 6) - a test of its own in the unit tests
    ["Things__ReadingsPerDay"] = "10000000",
    ["Boards__Port"] = udpPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
    ["Boards__Bind"] = "127.0.0.1",
    ["Boards__PingSeconds"] = "5",
    // The firmware's build (docs/ARCHITECTURE.md 11.4) with a stand-in for firmware\BUILD.BAT and ESP-IDF:
    // what a real build leaves behind, in seconds. A real ESP-IDF build is the panel demo's.
    ["Firmware__Sources"] = Path.Combine(run, "fw", "src"),
    ["Firmware__Idf"] = Path.Combine(run, "fw", "idf"),
    ["Firmware__IdfTools"] = Path.Combine(run, "fw", "tools"),
};
string mailDir = Path.Combine(run, "mail");
FakeFirmware(run);

// -- the first admin (and the first start of the empty database: the migrations) --
const string adminEmail = "admin@rig.test";
StringBuilder log = new StringBuilder();
Process? server = null;
Process cli = Process.Start(ServerStart($"admin create {adminEmail}"))!;
// both read at once: one read after the other waits for ever on a child that fills the other's pipe (a migration's error)
Task<string> cliOut = cli.StandardOutput.ReadToEndAsync();
Task<string> cliErr = cli.StandardError.ReadToEndAsync();
string cliText = await cliOut + await cliErr;
await cli.WaitForExitAsync();
(string adminPassword, string adminSecret) = Credentials(cliText);
if (cli.ExitCode != 0 || adminSecret.Length == 0)
{
    Console.WriteLine("FAIL  admin create\n" + cliText);
    return 1;
}

Console.WriteLine("admin create: printed a password, a TOTP secret and an otpauth URI");
bool migrated = cliText.Contains("migrations applied now");
await StartServer();
byte[] secret = Totp.FromBase32(adminSecret);

// -- the checks -------------------------------------------------------------
List<(string Name, bool Ok, string Note)> results = new List<(string Name, bool Ok, string Note)>();
void Check(string name, bool ok, string note = "")
{
    results.Add((name, ok, note));
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(note.Length > 0 ? "  - " + note : "")}");
}

// Every thing token this run was given: none may be found in the database or the log (only their hashes are kept).
List<string> thingTokens = new List<string>();

try
{
    Check("start: the empty database got its tables from the migrations, then the server found it up to date",
          migrated && log.ToString().Contains("schema up to date"));

    // The start refuses what is wrong (README.md 3): each run below must stop at once, saying why.
    StringBuilder refusals = new StringBuilder();
    async Task<(int Code, string Said)> StartAlone(Dictionary<string, string?> change)
    {
        ProcessStartInfo psi = ServerStart("");
        foreach ((string k, string? v) in change)
        {
            if (v is null)
            {
                psi.Environment.Remove(k);
            }
            else
            {
                psi.Environment[k] = v;
            }
        }

        psi.Environment["Urls"] = "http://localhost:" + FreePort();
        using Process p = Process.Start(psi)!;
        Task<string> o = p.StandardOutput.ReadToEndAsync();
        Task<string> e = p.StandardError.ReadToEndAsync();
        using CancellationTokenSource limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await p.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            p.Kill(entireProcessTree: true);      // it started after all: only this process
            return (-1, "it did not stop");
        }

        string text = await o + await e;
        refusals.Append(text);
        return (p.ExitCode, text);
    }

    (int code, string said) = await StartAlone(new() { ["Guard__Treshold"] = "5" });
    Check("start: an unknown key (a typo) stops the start and names it", code == 1 && said.Contains("Treshold"), code == 1 ? "" : said);
    (code, said) = await StartAlone(new() { ["Guard__Points"] = "lots" });
    Check("start: a value of the wrong type stops the start", code == 1 && said.Contains("Guard"), code == 1 ? "" : said);
    (code, said) = await StartAlone(new() { ["Things__ReadingEverySeconds"] = "0" });
    Check("start: a value out of its range stops the start and names it", code == 1 && said.Contains("ReadingEverySeconds"), code == 1 ? "" : said);
    (code, said) = await StartAlone(new() { ["Accounts__Pepper"] = null });
    Check("start: a database without Accounts:Pepper stops the start", code == 1 && said.Contains("Accounts:Pepper"), code == 1 ? "" : said);
    (code, said) = await StartAlone(new() { ["Admin__Key"] = "short" });
    Check("start: an admin key under 16 characters stops the start", code == 1 && said.Contains("Admin:Key"), code == 1 ? "" : said);
    (code, said) = await StartAlone(new() { ["Site__Url"] = null });
    Check("start: no Site:Url stops the start", code == 1 && said.Contains("Site:Url"), code == 1 ? "" : said);
    (code, said) = await StartAlone(new() { ["Db__Connection"] = $"Host=127.0.0.1;Port={FreePort()};Database=x;Username=x;Password=x;Timeout=2" });
    Check("start: a database that does not answer stops the start", code == 1 && said.Contains("does not answer"), code == 1 ? "" : said);
    (code, said) = await StartAlone(new() { ["Db__Connection"] = "" });
    Check("start: no Db:Connection stops the start", code == 1 && said.Contains("Db:Connection"), code == 1 ? "" : said);
    Check("start: the pepper is never printed, not even when the start is refused", !refusals.ToString().Contains(pepper));

    // Headers.
    using (Browser anon = new Browser(site))
    {
        HttpResponseMessage r = await anon.Get("/");
        System.Net.Http.Headers.HttpResponseHeaders h = r.Headers;
        string H(string n) => h.TryGetValues(n, out IEnumerable<string>? v) ? string.Join(",", v) : r.Content.Headers.TryGetValues(n, out IEnumerable<string>? cv) ? string.Join(",", cv) : "";
        Check("GET / answers 200 with the site's page", r.StatusCode == HttpStatusCode.OK && (await r.Content.ReadAsStringAsync()).Contains("OWLOS"));
        string csp = H("Content-Security-Policy");
        Check("header: Content-Security-Policy of this site only, frame-ancestors none, no eval (only this site's WebAssembly compiled)",
            csp.Contains("script-src 'self' 'wasm-unsafe-eval'") && csp.Contains("connect-src 'self'") && csp.Contains("frame-ancestors 'none'") &&
            !csp.Contains("'unsafe-eval'"),
            csp.Length > 0 ? "" : "missing");
        Check("header: X-Content-Type-Options nosniff", H("X-Content-Type-Options") == "nosniff");
        Check("header: Referrer-Policy", H("Referrer-Policy").Length > 0, H("Referrer-Policy"));
        Check("header: X-Frame-Options DENY", H("X-Frame-Options") == "DENY");
        Check("header: Permissions-Policy", H("Permissions-Policy").Contains("camera=()") && H("Permissions-Policy").Contains("serial=(self)"));
        Check("header: Cache-Control no-store", r.Headers.CacheControl?.NoStore ?? false);
        Check("header: no HSTS over plain http", H("Strict-Transport-Security").Length == 0);
        HttpResponseMessage health = await anon.Get("/health");
        Check("GET /health -> 200, the database answers", health.StatusCode == HttpStatusCode.OK);
    }

    // Register -> mail -> verify -> login -> me -> logout.
    const string email = "owner@rig.test";
    const string password = "a long rig password";
    using Browser owner = new Browser(site, "203.0.113.10");
    HttpResponseMessage reg = await owner.Post("/api/auth/register", new { email, password, name = "Rig Owner" });
    string regBody = await reg.Content.ReadAsStringAsync();
    Check("register -> 202 check your mail", reg.StatusCode == HttpStatusCode.Accepted && regBody.Contains("check_mail"));
    HttpResponseMessage reg2 = await owner.Post("/api/auth/register", new { email, password = "another rig password", name = "Someone" });
    Check("register again -> the same 202 (no enumeration)", reg2.StatusCode == HttpStatusCode.Accepted && await reg2.Content.ReadAsStringAsync() == regBody);
    HttpResponseMessage weak = await owner.Post("/api/auth/register", new { email = "weak@rig.test", password = "short", name = "W" });
    Check("register with a weak password -> 400 weak_password", (int)weak.StatusCode == 400 && await Code(weak) == "weak_password");
    HttpResponseMessage extra = await owner.Post("/api/auth/register", new { email = "extra@rig.test", password, name = "E", role = "admin" });
    Check("register with a field the call does not take -> 400 bad_request (strict JSON)", (int)extra.StatusCode == 400 && await Code(extra) == "bad_request");

    string verifyToken = LastLink(mailDir, email, "verify");
    Check("the verify mail is in the log folder", verifyToken.Length > 20, verifyToken.Length > 0 ? "" : "no mail found in " + mailDir);

    HttpResponseMessage login0 = await owner.Post("/api/auth/login", new { email, password });
    JsonElement? me0 = await owner.Json("/api/me");
    Check("login before verifying -> 200, verified false", login0.StatusCode == HttpStatusCode.OK && me0?.GetProperty("verified").GetBoolean() == false);
    Check("the session cookie is HttpOnly, SameSite=Lax", login0.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? sc) &&
        sc.Any(c => c.StartsWith("owl_session=") && c.Contains("httponly", StringComparison.OrdinalIgnoreCase) && c.Contains("samesite=lax", StringComparison.OrdinalIgnoreCase)));
    HttpResponseMessage early = await owner.Post("/api/things", new { name = "Too early" });
    Check("things: enrol before the e-mail is verified -> 403 not_verified", (int)early.StatusCode == 403 && await Code(early) == "not_verified");

    HttpResponseMessage verify = await owner.Post("/api/auth/verify", new { token = verifyToken });
    JsonElement? me1 = await owner.Json("/api/me");
    Check("verify -> 200, me says verified", verify.StatusCode == HttpStatusCode.OK && me1?.GetProperty("verified").GetBoolean() == true);
    Check("me has id, name, role - and no e-mail (it is not kept)", me1?.TryGetProperty("id", out _) == true && me1?.TryGetProperty("email", out _) == false &&
                                          me1?.GetProperty("name").GetString() == "Rig Owner" && me1?.GetProperty("role").GetString() == "user");
    HttpResponseMessage again = await owner.Post("/api/auth/verify", new { token = verifyToken });
    Check("the verify link works only once -> 400 bad_token", (int)again.StatusCode == 400 && await Code(again) == "bad_token");

    HttpResponseMessage evilPost = await owner.Post("/api/auth/logout", new { }, origin: "http://evil.test");
    Check("a POST from another site's page -> 403 bad_origin", (int)evilPost.StatusCode == 403 && await Code(evilPost) == "bad_origin");
    HttpResponseMessage ownPost = await owner.Post("/api/me/password", new { old = "wrong one", @new = "whatever long" }, origin: site);
    Check("a POST from the site's own page passes the Origin check", (int)ownPost.StatusCode == 401 && await Code(ownPost) == "bad_password");

    HttpResponseMessage patch = await owner.Send(HttpMethod.Patch, "/api/me", new { name = "Captain Rig" });
    Check("PATCH /api/me renames", patch.StatusCode == HttpStatusCode.OK && (await owner.Json("/api/me"))?.GetProperty("name").GetString() == "Captain Rig");
    JsonElement? sessions = await owner.Json("/api/me/sessions");
    Check("GET /api/me/sessions lists this one", sessions?.ValueKind == JsonValueKind.Array && sessions.Value.EnumerateArray().Any(s => s.GetProperty("current").GetBoolean()));
    HttpResponseMessage export = await owner.Get("/api/me/export");
    string exportText = await export.Content.ReadAsStringAsync();
    Check("GET /api/me/export has the account and its activity, says the address is not stored, and holds no address",
        export.StatusCode == HttpStatusCode.OK && exportText.Contains("\"verify\"") && exportText.Contains("Not stored") &&
        !exportText.Contains(email, StringComparison.OrdinalIgnoreCase));

    HttpResponseMessage logout = await owner.Post("/api/auth/logout", new { });
    HttpResponseMessage meAfter = await owner.Get("/api/me");
    Check("logout -> 200, then me -> 401 not_signed_in", logout.StatusCode == HttpStatusCode.OK && (int)meAfter.StatusCode == 401 && await Code(meAfter) == "not_signed_in");

    // Recover and reset: the same answer whatever the e-mail; the reset ends every session.
    using Browser other = new Browser(site, "203.0.113.11");
    await other.Post("/api/auth/login", new { email, password });
    Check("a second browser is signed in", (await other.Get("/api/me")).StatusCode == HttpStatusCode.OK);
    HttpResponseMessage rec1 = await owner.Post("/api/auth/recover", new { email });
    HttpResponseMessage rec2 = await owner.Post("/api/auth/recover", new { email = "nobody@rig.test" });
    Check("recover -> the same 202 for a known and an unknown e-mail",
        rec1.StatusCode == HttpStatusCode.Accepted && rec2.StatusCode == HttpStatusCode.Accepted &&
        await rec1.Content.ReadAsStringAsync() == await rec2.Content.ReadAsStringAsync());
    string resetToken = LastLink(mailDir, email, "reset");
    const string password2 = "the new rig password";
    HttpResponseMessage reset = await owner.Post("/api/auth/reset", new { token = resetToken, password = password2 });
    Check("reset with the mailed link -> 200", reset.StatusCode == HttpStatusCode.OK);
    Check("the reset ended the other browser's session", (int)(await other.Get("/api/me")).StatusCode == 401);
    HttpResponseMessage oldPw = await owner.Post("/api/auth/login", new { email, password });
    HttpResponseMessage newPw = await owner.Post("/api/auth/login", new { email, password = password2 });
    Check("the old password no longer works, the new one does", (int)oldPw.StatusCode == 401 && newPw.StatusCode == HttpStatusCode.OK);
    const string password3 = "the third rig password";
    HttpResponseMessage chg = await owner.Post("/api/me/password", new { old = password2, @new = password3 });
    Check("change password -> 200", chg.StatusCode == HttpStatusCode.OK);

    // -- things (README.md 6): a person enrols a board, the board reports, the person reads and sets ----
    HttpResponseMessage enrol = await owner.Post("/api/things", new { name = "  Rig board  " });
    JsonElement? enrolled = await Body(enrol);
    string thingId = enrolled?.GetProperty("thing").GetProperty("id").GetString() ?? "";
    string thingToken = enrolled?.GetProperty("token").GetString() ?? "";
    thingTokens.Add(thingToken);
    Check("things: enrol -> 201, the thing (its name trimmed) and its token, once",
        (int)enrol.StatusCode == 201 && thingToken.Length >= 40 && enrolled?.GetProperty("thing").GetProperty("name").GetString() == "Rig board" &&
        enrolled?.GetProperty("thing").GetProperty("online").GetBoolean() == false);
    JsonElement? listed0 = await owner.Json("/api/things");
    Check("things: the list holds it, and no token", listed0?.GetArrayLength() == 1 && !listed0.Value.ToString().Contains(thingToken));

    // The board: the firmware's own call, its token in Authorization, no cookie, no Origin.
    using Browser board = new Browser(site, "203.0.113.50") { Bearer = thingToken };
    object Report(string temperature, string led) => new
    {
        board = "esp32s3",
        firmware = "owlos 2.0.0",
        properties = new object[]
        {
            new { driver = "bme280", name = "temperature", type = "float", access = "read", unit = "C", value = temperature },
            new { driver = "led", name = "on", type = "bool", access = "write", unit = "", value = led },
            new { driver = "wifi", name = "ssid", type = "text", access = "read", unit = "", value = "rig-net" },
        },
    };
    HttpResponseMessage first = await board.Post("/api/thing/report", Report("21.50", "false"));
    JsonElement? firstAnswer = await Body(first);
    Check("board: the first report -> 200, nothing desired, report again in 10 s",
        first.StatusCode == HttpStatusCode.OK && firstAnswer?.GetProperty("desired").GetArrayLength() == 0 &&
        firstAnswer?.GetProperty("reportEverySeconds").GetInt32() == 10, firstAnswer?.ToString() ?? $"{(int)first.StatusCode}");
    JsonElement? card = await owner.Json($"/api/things/{thingId}");
    JsonElement[] props = card?.GetProperty("properties").EnumerateArray().ToArray() ?? [];
    Check("things: the card says online, the board, the firmware and the three properties in one spelling",
        card?.GetProperty("thing").GetProperty("online").GetBoolean() == true && card?.GetProperty("thing").GetProperty("board").GetString() == "esp32s3" &&
        card?.GetProperty("thing").GetProperty("firmware").GetString() == "owlos 2.0.0" && props.Length == 3 &&
        props.Any(p => p.GetProperty("name").GetString() == "temperature" && p.GetProperty("value").GetString() == "21.5" && p.GetProperty("unit").GetString() == "C"),
        card?.ToString() ?? "no card");

    HttpResponseMessage set = await owner.Send(HttpMethod.Put, $"/api/things/{thingId}/properties/led/on", new { value = "1" });
    JsonElement? setBody = await Body(set);
    Check("things: set a writable property -> 200, desired in its own spelling", set.StatusCode == HttpStatusCode.OK && setBody?.GetProperty("desired").GetString() == "true",
        setBody?.ToString() ?? "");
    HttpResponseMessage ro = await owner.Send(HttpMethod.Put, $"/api/things/{thingId}/properties/bme280/temperature", new { value = "30" });
    Check("things: set a property the board only reports -> 409 read_only", (int)ro.StatusCode == 409 && await Code(ro) == "read_only");
    HttpResponseMessage badValue = await owner.Send(HttpMethod.Put, $"/api/things/{thingId}/properties/led/on", new { value = "bright" });
    Check("things: a value not of the property's type -> 400 bad_value", (int)badValue.StatusCode == 400 && await Code(badValue) == "bad_value");
    await Task.Delay(2100);                                      // past Things:ReadingEverySeconds (2 here)
    JsonElement? wished = await Body(await board.Post("/api/thing/report", Report("21.7", "false")));
    JsonElement? wish = wished?.GetProperty("desired").EnumerateArray().FirstOrDefault();
    Check("board: the next report's answer carries the wish (led.on = true)",
        wish?.ValueKind == JsonValueKind.Object && wish.Value.GetProperty("driver").GetString() == "led" && wish.Value.GetProperty("value").GetString() == "true",
        wished?.ToString() ?? "");
    JsonElement? done = await Body(await board.Post("/api/thing/report", Report("21.9", "true")));
    Check("board: it reports the wish carried out -> the wish is gone", done?.GetProperty("desired").GetArrayLength() == 0, done?.ToString() ?? "");
    JsonElement? history = await owner.Json($"/api/things/{thingId}/readings/bme280/temperature?hours=1");
    double[] values = history?.EnumerateArray().Select(r => r.GetProperty("value").GetDouble()).ToArray() ?? [];
    Check("things: the history takes one reading per 2 s at most, oldest first (21.5, 21.7 - not the third report's 21.9)",
        values.SequenceEqual(new[] { 21.5, 21.7 }), string.Join(", ", values));
    HttpResponseMessage noHours = await owner.Get($"/api/things/{thingId}/readings/bme280/temperature?hours=0");
    Check("things: a history of 0 hours -> 400 bad_request", (int)noHours.StatusCode == 400 && await Code(noHours) == "bad_request");

    HttpResponseMessage badReport = await board.Post("/api/thing/report", new { board = "esp32s3", properties = new object[] { new { driver = "BME280", name = "t", type = "float", value = "1" } } });
    Check("board: a property id that is not a small word -> 400 bad_property", (int)badReport.StatusCode == 400 && await Code(badReport) == "bad_property");
    HttpResponseMessage unknownField = await board.PostRaw("/api/thing/report", "{\"board\":\"esp32s3\",\"reboot\":true}");
    Check("board: a field the call does not take -> 400 bad_request (strict JSON)", (int)unknownField.StatusCode == 400 && await Code(unknownField) == "bad_request");
    HttpResponseMessage notJson = await board.PostRaw("/api/thing/report", "{\"board\":");
    Check("board: a body that is not JSON -> 400 bad_request", (int)notJson.StatusCode == 400 && await Code(notJson) == "bad_request");

    using (Browser stranger = new Browser(site, "203.0.113.51"))
    {
        HttpResponseMessage none = await stranger.Post("/api/thing/report", Report("1", "false"));
        Check("board: no token -> 401 bad_thing_token", (int)none.StatusCode == 401 && await Code(none) == "bad_thing_token");
        stranger.Bearer = "not-the-token-of-any-thing-at-all-not-at-all";
        List<int> wrong = new List<int>();
        for (int i = 0; i < 30; i++)
        {
            wrong.Add((int)(await stranger.Post("/api/thing/report", Report("1", "false"))).StatusCode);
        }

        Check("board: a wrong token -> 401, thirty times - no IP-guard points for an old board's token (the owner's address is safe)",
            wrong.All(s => s == 401) && (await stranger.Get("/")).StatusCode == HttpStatusCode.OK, string.Join(",", wrong.Distinct()));
        stranger.Bearer = null;
        stranger.Cookies.Add(new Uri(site), new Cookie("owl_session", owner.Cookie("owl_session") ?? "x"));
        HttpResponseMessage personAsThing = await stranger.Post("/api/thing/report", Report("1", "false"));
        Check("board: a person's session cookie is no thing -> 401", (int)personAsThing.StatusCode == 401);
    }

    HttpResponseMessage thingAsPerson = await board.Get("/api/things");
    Check("a thing's token is no person -> /api/things 401 not_signed_in", (int)thingAsPerson.StatusCode == 401 && await Code(thingAsPerson) == "not_signed_in");

    // Another person: none of it is theirs.
    using Browser fresh = new Browser(site, "203.0.113.62");
    await fresh.Post("/api/auth/register", new { email = "fresh@rig.test", password = "the fresh rig password", name = "Fresh" });
    await fresh.Post("/api/auth/verify", new { token = LastLink(mailDir, "fresh@rig.test", "verify") });
    await fresh.Post("/api/auth/login", new { email = "fresh@rig.test", password = "the fresh rig password" });
    HttpResponseMessage othersCard = await fresh.Get($"/api/things/{thingId}");
    HttpResponseMessage othersSet = await fresh.Send(HttpMethod.Put, $"/api/things/{thingId}/properties/led/on", new { value = "false" });
    HttpResponseMessage othersDelete = await fresh.Send(HttpMethod.Delete, $"/api/things/{thingId}", null);
    Check("things: another person's thing is not found - card, set, delete -> 404",
        (int)othersCard.StatusCode == 404 && (int)othersSet.StatusCode == 404 && (int)othersDelete.StatusCode == 404 && (await fresh.Json("/api/things"))?.GetArrayLength() == 0);

    // -- controllers over UDP (docs/PROTOCOL.md): a board in C# (tests/FakeBoard) and the server's gateway ----
    HttpResponseMessage udpEnrol = await owner.Post("/api/things", new { name = "UDP board", chip = "esp32" });
    JsonElement? udpEnrolled = await Body(udpEnrol);
    string udpId = udpEnrolled?.GetProperty("thing").GetProperty("id").GetString() ?? "";
    thingTokens.Add(udpEnrolled?.GetProperty("token").GetString() ?? "");
    SetupLine? udpLine = SetupLine.Parse(udpEnrolled?.GetProperty("setupLine").GetString());
    // The setup line holds the board's secret: a failure says only the status, never the line.
    Check("udp: enrol -> 201 with a setup line for this server's UDP port and this controller",
        (int)udpEnrol.StatusCode == 201 && udpLine is not null && udpLine.Port == udpPort && udpLine.Id.ToString() == udpId, $"{(int)udpEnrol.StatusCode}");
    using CancellationTokenSource udpStop = new CancellationTokenSource();
    BoardClient udpBoard = new BoardClient((udpLine ?? new SetupLine("x", 1, Guid.Empty, "")) with { Host = "127.0.0.1" }, BoardSetup.Esp32(9),
                                           new UdpWay(new IPEndPoint(IPAddress.Loopback, udpPort)));
    udpBoard.Declare("dht1", "state", ValueKind.Text, false, "", WireValue.OfText("ok"));
    udpBoard.Declare("dht1", "temperature", ValueKind.Float, false, "C", WireValue.OfFloat(21.5f));
    udpBoard.Declare("relay1", "state", ValueKind.Text, false, "", WireValue.OfText("ok"));
    udpBoard.Declare("relay1", "on", ValueKind.Bool, true, "", WireValue.OfBool(false));
    Task udpRun = udpBoard.Run(udpStop.Token);
    bool udpUp = await udpBoard.Until(b => b.Reports >= 1 && b.Pings >= 1, TimeSpan.FromSeconds(20));
    Check("udp: the board says HELLO, is welcomed, declares its values, reports and pings", udpUp && udpBoard.Declares == 1,
        $"stage {udpBoard.Stage}, error {udpBoard.LastError}, {udpBoard.Reports} reports, {udpBoard.Pings} pings");
    // A PING is ACKed as it comes, and its values (the signal) are saved after: the card is read until it has them.
    JsonElement? udpCard = null;
    int udpReads = 0;
    while (udpReads < 50)
    {
        udpCard = await owner.Json($"/api/things/{udpId}");
        udpReads++;
        if (udpCard?.GetProperty("thing").GetProperty("rssi").ValueKind == JsonValueKind.Number)
        {
            break;
        }

        await Task.Delay(100);
    }

    JsonElement[] udpProps = udpCard?.GetProperty("properties").EnumerateArray().ToArray() ?? [];
    bool udpSignal = udpCard?.GetProperty("thing").GetProperty("rssi").ValueKind == JsonValueKind.Number &&
                     udpCard?.GetProperty("thing").GetProperty("rssi").GetInt32() == -61;
    Check("udp: the card says online, its chip, firmware, signal, and its values",
        udpCard?.GetProperty("thing").GetProperty("online").GetBoolean() == true && udpCard?.GetProperty("thing").GetProperty("chip").GetString() == "esp32" &&
        udpCard?.GetProperty("thing").GetProperty("firmware").GetString() == "0.1.0-fake" && udpSignal &&
        udpProps.Any(p => p.GetProperty("driver").GetString() == "dht1" && p.GetProperty("name").GetString() == "temperature" && p.GetProperty("value").GetString() == "21.5"),
        $"read {udpReads} times: {udpCard?.ToString() ?? "no card"}");

    // A wish: the panel sets it over HTTP, the board gets it over UDP at once, and the panel's live stream says it.
    using CancellationTokenSource liveTime = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    HttpResponseMessage live = await owner.Stream("/api/live", liveTime.Token);
    Check("live: GET /api/live -> 200, text/event-stream", live.StatusCode == HttpStatusCode.OK && live.Content.Headers.ContentType?.MediaType == "text/event-stream",
        $"{(int)live.StatusCode}");
    using StreamReader liveEvents = new StreamReader(await live.Content.ReadAsStreamAsync(liveTime.Token));
    Task<string> wishEvent = NextEvent(liveEvents, "wish", liveTime.Token);
    HttpResponseMessage udpWish = await owner.Send(HttpMethod.Put, $"/api/things/{udpId}/properties/relay1/on", new { value = "true" });
    Check("udp: a wish set in the panel reaches the board at once (a SET, not the next report)",
        udpWish.StatusCode == HttpStatusCode.OK && await udpBoard.Until(b => b.Get("relay1", "on")?.Bool == true, TimeSpan.FromSeconds(10)));
    string wishData = await wishEvent;
    Check("live: the wish comes as an event, with its controller, device, value", wishData.Contains(udpId) && wishData.Contains("\"value\":\"true\""), wishData);
    liveTime.Cancel();

    // The wiring: kept only when it fits the chip, then carried to the board by a transfer.
    object udpWiring = new
    {
        chip = "esp32",
        devices = new object[]
        {
            new { id = "dht1", driver = "dht", title = "Kitchen air", place = "own", pins = new Dictionary<string, int> { ["data"] = 4 } },
            new { id = "relay1", driver = "relay", title = "Lamp", place = "own", pins = new Dictionary<string, int> { ["out"] = 5 } },
        },
    };
    HttpResponseMessage wired = await owner.Send(HttpMethod.Put, $"/api/things/{udpId}/wiring", udpWiring);
    Check("udp: PUT wiring -> 200, and the board takes it by a transfer",
        wired.StatusCode == HttpStatusCode.OK && await udpBoard.Until(b => b.WiringsTaken == 1, TimeSpan.FromSeconds(10)),
        $"{(int)wired.StatusCode} {await wired.Content.ReadAsStringAsync()}");
    bool onBoard = false;
    for (int i = 0; i < 50 && !onBoard; i++)
    {
        onBoard = (await owner.Json($"/api/things/{udpId}/wiring"))?.GetProperty("onBoard").GetBoolean() == true;
        await Task.Delay(100);
    }

    Check("udp: GET wiring then says the board runs it (the same CRC on both sides)", onBoard);
    object flashPin = new
    {
        chip = "esp32",
        devices = new object[] { new { id = "dht1", driver = "dht", title = "Air", place = "own", pins = new Dictionary<string, int> { ["data"] = 6 } } },
    };
    HttpResponseMessage refused = await owner.Send(HttpMethod.Put, $"/api/things/{udpId}/wiring", flashPin);
    JsonElement? refusedBody = await Body(refused);
    Check("udp: a pin the chip keeps for its flash -> 400 bad_wiring, the problem named at its device",
        (int)refused.StatusCode == 400 && refusedBody?.GetProperty("error").GetString() == "bad_wiring" &&
        refusedBody?.GetProperty("problems").EnumerateArray().Any(p => p.GetProperty("device").GetString() == "dht1") == true, refusedBody?.ToString() ?? "");
    JsonElement? catalog = await owner.Json("/api/catalog");
    Check("catalog: the chips with every pin spelled out, and the drivers",
        catalog?.GetProperty("chips").EnumerateArray().Any(c => c.GetProperty("id").GetString() == "esp32" &&
            c.GetProperty("pins").EnumerateArray().Any(p => p.GetProperty("gpio").GetInt32() == 6 && p.GetProperty("reserved").GetString()?.Length > 0)) == true &&
        catalog?.GetProperty("drivers").EnumerateArray().Any(d => d.GetProperty("id").GetString() == "dht") == true);

    // A board OWLOS knows (catalog/boards.json): the panel sends its devices as the wiring of a new controller
    JsonElement aqBoard = catalog?.GetProperty("boards").EnumerateArray().FirstOrDefault(x => x.GetProperty("id").GetString() == "air_quality") ?? default;
    Check("catalog: the boards OWLOS knows, the Air Quality with its chip and its devices",
        aqBoard.ValueKind == JsonValueKind.Object && aqBoard.GetProperty("chip").GetString() == "esp32" && aqBoard.GetProperty("devices").GetArrayLength() == 8);
    JsonElement? aqAdded = await Body(await owner.Post("/api/things", new { name = "Bedroom air", chip = "esp32" }));
    string aqId = aqAdded?.GetProperty("thing").GetProperty("id").GetString() ?? "";
    thingTokens.Add(aqAdded?.GetProperty("token").GetString() ?? "");
    HttpResponseMessage aqWired = await owner.Send(HttpMethod.Put, $"/api/things/{aqId}/wiring",
        new { chip = "esp32", devices = aqBoard.ValueKind == JsonValueKind.Object ? aqBoard.GetProperty("devices") : default });
    JsonElement? aqWiring = await Body(aqWired);
    Check("wiring: a controller wired as the Air Quality board - its eight devices kept, three on one converter",
        aqWired.IsSuccessStatusCode && aqWiring?.GetProperty("devices").GetArrayLength() == 8 &&
        aqWiring?.GetProperty("devices").EnumerateArray().Count(d => d.GetProperty("driver").GetString() == "ads1x15") == 3, aqWiring?.ToString() ?? "");
    HttpResponseMessage aqGone = await owner.Send(HttpMethod.Delete, $"/api/things/{aqId}", null);
    Check("wiring: the Air Quality controller removed again (the counts below are of the house without it)", aqGone.IsSuccessStatusCode);

    // The record: a restart ends a link and opens one that says so; a goodbye ends the last.
    udpBoard.Restart();
    Check("udp: the board restarts and is welcomed again", await udpBoard.Until(b => b.Welcomes == 2 && b.Reports >= 2, TimeSpan.FromSeconds(15)));
    JsonElement? record = await owner.Json($"/api/things/{udpId}/links?days=1");
    JsonElement[] records = record?.GetProperty("links").EnumerateArray().ToArray() ?? [];
    Check("udp: its links - the first ended as restarted, the newest says it restarted (software)",
        records.Length == 2 && records[1].GetProperty("endReason").GetString() == "restarted" && records[0].GetProperty("restarted").GetBoolean() &&
        records[0].GetProperty("reset").GetString() == "software" && record?.GetProperty("restarts").GetInt32() == 1, record?.ToString() ?? "");
    udpBoard.Leave();
    await Task.WhenAny(udpRun, Task.Delay(TimeSpan.FromSeconds(5)));
    string lastEnd = "";
    for (int i = 0; i < 50 && lastEnd != "bye"; i++)
    {
        lastEnd = (await owner.Json($"/api/things/{udpId}/links?days=1"))?.GetProperty("links")[0].GetProperty("endReason").GetString() ?? "";
        await Task.Delay(100);
    }

    Check("udp: the board says goodbye -> its link ends as bye", lastEnd == "bye", lastEnd);
    JsonElement? afterBye = await owner.Json($"/api/things/{udpId}");
    Check("udp: after its goodbye the card says offline at once (not a minute later)",
        afterBye?.GetProperty("thing").GetProperty("online").GetBoolean() == false, afterBye?.GetProperty("thing").ToString() ?? "");

    // -- a display (docs/ARCHITECTURE.md 8): the server draws what it shows and sends it as frames (docs/PROTOCOL.md 8) ----
    HttpResponseMessage screenEnrol = await owner.Post("/api/things", new { name = "Shelf display", chip = "esp32" });
    JsonElement? screenEnrolled = await Body(screenEnrol);
    string screenId = screenEnrolled?.GetProperty("thing").GetProperty("id").GetString() ?? "";
    thingTokens.Add(screenEnrolled?.GetProperty("token").GetString() ?? "");
    SetupLine screenLine = SetupLine.Parse(screenEnrolled?.GetProperty("setupLine").GetString()) ?? new SetupLine("x", 1, Guid.Empty, "");
    object screenWiring = new
    {
        chip = "esp32",
        devices = new object[]
        {
            new
            {
                id = "oled1", driver = "ssd1306", title = "Shelf", place = "own", pins = new Dictionary<string, int> { ["sda"] = 21, ["scl"] = 22 },
                options = new Dictionary<string, int> { ["height"] = 32 },
            },
        },
    };
    HttpResponseMessage screenWired = await owner.Send(HttpMethod.Put, $"/api/things/{screenId}/wiring", screenWiring);
    using CancellationTokenSource screenStop = new CancellationTokenSource();
    BoardClient screenBoard = new BoardClient(screenLine with { Host = "127.0.0.1" }, BoardSetup.Esp32(10), new UdpWay(new IPEndPoint(IPAddress.Loopback, udpPort)));
    Task screenRun = screenBoard.Run(screenStop.Token);
    Check("screens: a display's controller takes its wiring, then its first picture (the clock) by a transfer",
        screenWired.StatusCode == HttpStatusCode.OK && await screenBoard.Until(b => b.WiringsTaken >= 1 && b.FramesTaken >= 1, TimeSpan.FromSeconds(20)),
        $"{(int)screenWired.StatusCode}, stage {screenBoard.Stage}, {screenBoard.WiringsTaken} wirings, {screenBoard.FramesTaken} frames");

    // What the panel lists is what the board holds (the clock may move on a minute meanwhile: asked again then).
    JsonElement? screen = null;
    string held = "";
    for (int i = 0; i < 50; i++)
    {
        held = screenBoard.FrameOf(0)?.Crc.ToString("x8") ?? "";
        screen = (await owner.Json("/api/screens"))?.EnumerateArray().FirstOrDefault(s => s.GetProperty("thingId").GetString() == screenId);
        if (screen?.ValueKind == JsonValueKind.Object && screen.Value.GetProperty("state").GetString() == "shown" && screen.Value.GetProperty("picture").GetString() == held)
        {
            break;
        }

        await Task.Delay(100);
    }

    Check("screens: GET /api/screens lists it - 128 x 32, one colour, the clock, shown, the very picture the board holds",
        screen?.ValueKind == JsonValueKind.Object && screen.Value.GetProperty("device").GetString() == "oled1" && screen.Value.GetProperty("width").GetInt32() == 128 &&
        screen.Value.GetProperty("height").GetInt32() == 32 && screen.Value.GetProperty("mono").GetBoolean() &&
        screen.Value.GetProperty("dashboardId").ValueKind == JsonValueKind.Null && screen.Value.GetProperty("state").GetString() == "shown" &&
        held.Length == 8 && screen.Value.GetProperty("picture").GetString() == held,
        $"{screen?.ToString() ?? "not listed"}; the board holds {held}");
    JsonElement[] zones = (await owner.Json("/api/screens/zones"))?.EnumerateArray().ToArray() ?? [];
    string zone = zones.Skip(1).FirstOrDefault().ValueKind == JsonValueKind.Object ? zones[1].GetProperty("id").GetString() ?? "" : "";
    HttpResponseMessage zoned = await owner.Send(HttpMethod.Put, $"/api/things/{screenId}/screens/oled1", new { dashboardId = (Guid?)null, timeZone = zone });
    JsonElement? zonedBody = await Body(zoned);
    Check("screens: the zones this server knows, UTC first; the display keeps one of them -> 200",
        zones.Length > 20 && zones[0].GetProperty("id").GetString() == "UTC" && zoned.StatusCode == HttpStatusCode.OK &&
        zonedBody?.GetProperty("timeZone").GetString() == zone && zonedBody?.GetProperty("timeZoneKnown").GetBoolean() == true,
        $"{zones.Length} zones; {(int)zoned.StatusCode} {zonedBody}");
    HttpResponseMessage noZone = await owner.Send(HttpMethod.Put, $"/api/things/{screenId}/screens/oled1", new { timeZone = "Nowhere/No_Such_Place" });
    Check("screens: a zone this server does not know -> 400 bad_request", (int)noZone.StatusCode == 400 && await Code(noZone) == "bad_request", $"{(int)noZone.StatusCode}");
    HttpResponseMessage png = await owner.Get($"/api/things/{screenId}/screens/oled1/picture.png");
    byte[] pngBytes = await png.Content.ReadAsByteArrayAsync();
    Check("screens: its picture as a PNG, for the panel",
        png.StatusCode == HttpStatusCode.OK && png.Content.Headers.ContentType?.MediaType == "image/png" && pngBytes.Length > 8 &&
        pngBytes.Take(8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
        $"{(int)png.StatusCode} {png.Content.Headers.ContentType} {pngBytes.Length} B");
    HttpResponseMessage othersScreen = await fresh.Send(HttpMethod.Put, $"/api/things/{screenId}/screens/oled1", new { dashboardId = (Guid?)null, timeZone = "UTC" });
    HttpResponseMessage othersPicture = await fresh.Get($"/api/things/{screenId}/screens/oled1/picture.png");
    HttpResponseMessage noDisplay = await owner.Send(HttpMethod.Put, $"/api/things/{udpId}/screens/dht1", new { dashboardId = (Guid?)null, timeZone = "UTC" });
    Check("screens: another person's display, and a device that is no display -> 404",
        (int)othersScreen.StatusCode == 404 && (int)othersPicture.StatusCode == 404 && (int)noDisplay.StatusCode == 404,
        $"{(int)othersScreen.StatusCode} {(int)othersPicture.StatusCode} {(int)noDisplay.StatusCode}");
    // -- the firmware the server builds (docs/ARCHITECTURE.md 11.4): the controller's screens built in ----
    // From another address, as a phone that changed its network: the owner's requests a minute stay for the checks after.
    owner.Address = "203.0.113.12";
    HttpResponseMessage buildAsked = await owner.Post($"/api/things/{screenId}/builds", new { });
    JsonElement? buildBody = await Body(buildAsked);
    string buildId = buildBody?.GetProperty("id").GetString() ?? "";
    string buildVersion = buildBody?.GetProperty("version").GetString() ?? "";
    Check("firmware: POST .../builds -> 200, it waits for the server's builder, its version names its key",
        buildAsked.StatusCode == HttpStatusCode.OK && buildBody?.GetProperty("state").GetString() is "queued" or "running" &&
        buildBody?.GetProperty("chip").GetString() == "esp32" && Regex.IsMatch(buildVersion, "^0\\.1\\.0\\+[0-9a-f]{12}$"),
        $"{(int)buildAsked.StatusCode} {buildBody}");
    JsonElement? built = null;
    for (int i = 0; i < 300; i++)
    {
        built = await owner.Json($"/api/builds/{buildId}");
        if (built?.GetProperty("state").GetString() is "done" or "failed")
        {
            break;
        }

        await Task.Delay(100);
    }

    Check("firmware: the builder builds it -> done, its size, not taken from before",
        built?.GetProperty("state").GetString() == "done" && built?.GetProperty("size").GetInt64() > 0 && built?.GetProperty("cached").GetBoolean() == false &&
        built?.GetProperty("finished").ValueKind == JsonValueKind.String,
        built?.ToString() ?? "no build");
    string buildLog = "";
    using (CancellationTokenSource logTime = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
    {
        HttpResponseMessage logStream = await owner.Stream($"/api/builds/{buildId}/log", logTime.Token);
        try
        {
            buildLog = await logStream.Content.ReadAsStringAsync(logTime.Token);
        }
        catch (OperationCanceledException)
        {
            // what came is checked
        }

        Check("firmware: its log as server-sent events, whole, then \"end\" with the build; none of the server's folders in it",
            logStream.Content.Headers.ContentType?.MediaType == "text/event-stream" && buildLog.Contains("event: log") &&
            buildLog.Contains("data: [1/2] Building C object for esp32 in <firmware>") && buildLog.Contains("event: end") &&
            buildLog.Contains("\"state\":\"done\"") && !buildLog.Contains(run, StringComparison.OrdinalIgnoreCase),
            buildLog.Length > 600 ? buildLog[..600] : buildLog);
    }

    HttpResponseMessage manifest = await owner.Get($"/api/builds/{buildId}/manifest.json");
    string manifestText = await manifest.Content.ReadAsStringAsync();
    HttpResponseMessage app = await owner.Get($"/api/builds/{buildId}/owlos.bin");
    string appText = Encoding.UTF8.GetString(await app.Content.ReadAsByteArrayAsync());
    HttpResponseMessage noHeader = await owner.Get($"/api/builds/{buildId}/built_screens.h");
    HttpResponseMessage noElf = await owner.Get($"/api/builds/{buildId}/owlos.elf");
    Check("firmware: its manifest and parts for the panel to write; the firmware holds its id; nothing else of the folder",
        manifest.StatusCode == HttpStatusCode.OK && manifest.Content.Headers.ContentType?.MediaType == "application/json" &&
        manifestText.Contains($"\"version\": \"{buildVersion}\"") && app.StatusCode == HttpStatusCode.OK &&
        app.Content.Headers.ContentType?.MediaType == "application/octet-stream" &&
        appText.Contains($"#define OWL_BUILD_ID \"{buildVersion[^12..]}\"") && appText.Contains("#define OWL_BUILT_SCREENS 1") &&
        (int)noHeader.StatusCode == 404 && (int)noElf.StatusCode == 404,
        $"{(int)manifest.StatusCode} {(int)app.StatusCode} {appText.Length} B {(int)noHeader.StatusCode} {(int)noElf.StatusCode}");
    HttpResponseMessage buildAgain = await owner.Post($"/api/things/{screenId}/builds", new { });
    JsonElement? againBody = await Body(buildAgain);
    JsonElement? buildList = await owner.Json($"/api/things/{screenId}/builds");
    Check("firmware: the same inputs again -> done at once, taken from before; the list has both, newest first",
        buildAgain.StatusCode == HttpStatusCode.OK && againBody?.GetProperty("state").GetString() == "done" && againBody?.GetProperty("cached").GetBoolean() == true &&
        againBody?.GetProperty("version").GetString() == buildVersion && buildList?.GetProperty("can").GetBoolean() == true &&
        buildList?.GetProperty("builds").GetArrayLength() == 2 &&
        buildList?.GetProperty("builds")[0].GetProperty("id").GetString() == againBody?.GetProperty("id").GetString(),
        $"{(int)buildAgain.StatusCode} {againBody}; {buildList}");
    HttpResponseMessage othersBuild = await fresh.Get($"/api/builds/{buildId}");
    HttpResponseMessage othersLog = await fresh.Get($"/api/builds/{buildId}/log");
    HttpResponseMessage othersFile = await fresh.Get($"/api/builds/{buildId}/manifest.json");
    HttpResponseMessage othersStart = await fresh.Post($"/api/things/{screenId}/builds", new { });
    HttpResponseMessage othersList = await fresh.Get($"/api/things/{screenId}/builds");
    Check("firmware: another person's build, its log, its files, and building their controller -> 404",
        (int)othersBuild.StatusCode == 404 && (int)othersLog.StatusCode == 404 && (int)othersFile.StatusCode == 404 &&
        (int)othersStart.StatusCode == 404 && (int)othersList.StatusCode == 404,
        $"{(int)othersBuild.StatusCode} {(int)othersLog.StatusCode} {(int)othersFile.StatusCode} {(int)othersStart.StatusCode} {(int)othersList.StatusCode}");
    HttpResponseMessage noScreen = await owner.Post($"/api/things/{udpId}/builds", new { });
    Check("firmware: a controller with no display has no screens to build in -> 409 conflict",
        (int)noScreen.StatusCode == 409 && await Code(noScreen) == "conflict", $"{(int)noScreen.StatusCode}");
    owner.Address = "203.0.113.10";

    screenBoard.Leave();
    await Task.WhenAny(screenRun, Task.Delay(TimeSpan.FromSeconds(5)));
    HttpResponseMessage screenGone = await owner.Send(HttpMethod.Delete, $"/api/things/{screenId}", null);
    bool screenListed = (await owner.Json("/api/screens"))?.EnumerateArray().Any(s => s.GetProperty("thingId").GetString() == screenId) ?? true;
    Check("screens: its controller deleted -> its display is gone from the list", screenGone.StatusCode == HttpStatusCode.OK && !screenListed,
        $"{(int)screenGone.StatusCode}, listed {screenListed}");

    // -- the firmware's own C (firmware/pc): owl_proto, what the boards run, built for this PC by its BUILD.BAT -
    //    a controller of made-up devices against this server. The checks above, again, on the boards' own C:
    //    HELLO, the wiring, its values, a wish, a display's frames, a goodbye; then all of it with packets lost.
    string pcFolder = Path.GetFullPath(Path.Combine(root, "..", "firmware", "pc"));
    int pcBuilt = -1;
    string pcBuildSaid = "";
    if (OperatingSystem.IsWindows())
    {
        ProcessStartInfo pcBuildStart = new ProcessStartInfo("cmd.exe")
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = pcFolder };
        pcBuildStart.ArgumentList.Add("/c");
        pcBuildStart.ArgumentList.Add(Path.Combine(pcFolder, "BUILD.BAT"));
        using Process pcBuild = Process.Start(pcBuildStart)!;
        Task<string> pcBuildOutput = pcBuild.StandardOutput.ReadToEndAsync();
        Task<string> pcBuildErrors = pcBuild.StandardError.ReadToEndAsync();
        await pcBuild.WaitForExitAsync();
        pcBuilt = pcBuild.ExitCode;
        pcBuildSaid = await pcBuildOutput + await pcBuildErrors;
    }

    if (pcBuilt is -1 or 9)
    {
        Console.WriteLine("SKIP  firmware: owlpc is built by firmware\\pc\\BUILD.BAT, which needs Windows and Visual Studio 2022's C++ tools");
    }
    else
    {
        Check("firmware: the C core builds for this PC and passes its own checks (owltest)", pcBuilt == 0 && pcBuildSaid.Contains(" 0 failed"),
            pcBuilt == 0 ? "" : LastLines(pcBuildSaid, 12));
    }

    if (pcBuilt == 0)
    {
        HttpResponseMessage pcEnrol = await owner.Post("/api/things", new { name = "PC board", chip = "esp32" });
        JsonElement? pcEnrolled = await Body(pcEnrol);
        string pcId = pcEnrolled?.GetProperty("thing").GetProperty("id").GetString() ?? "";
        thingTokens.Add(pcEnrolled?.GetProperty("token").GetString() ?? "");
        SetupLine pcLine = (SetupLine.Parse(pcEnrolled?.GetProperty("setupLine").GetString()) ?? new SetupLine("x", 1, Guid.Empty, "")) with { Host = "127.0.0.1" };
        object pcWiring = new
        {
            chip = "esp32",
            devices = new object[]
            {
                new { id = "dht1", driver = "dht", title = "Air", place = "own", pins = new Dictionary<string, int> { ["data"] = 4 } },
                new { id = "relay1", driver = "relay", title = "Lamp", place = "own", pins = new Dictionary<string, int> { ["out"] = 26 } },
                new
                {
                    id = "lcd1", driver = "ili9341", title = "Hall", place = "own",
                    pins = new Dictionary<string, int> { ["sclk"] = 18, ["mosi"] = 23, ["cs"] = 5, ["dc"] = 16 },
                },
            },
        };
        HttpResponseMessage pcWired = await owner.Send(HttpMethod.Put, $"/api/things/{pcId}/wiring", pcWiring);
        Check("owlpc: a controller for the PC board, wired: a sensor, a relay, a 320 x 240 display",
            (int)pcEnrol.StatusCode == 201 && pcWired.StatusCode == HttpStatusCode.OK, $"{(int)pcEnrol.StatusCode} {(int)pcWired.StatusCode} {await pcWired.Content.ReadAsStringAsync()}");

        string pcOut = Path.Combine(run, "owlpc");
        Directory.CreateDirectory(pcOut);
        (Process pc, List<string> pcSaid) = StartPcBoard(pcFolder, pcOut, pcLine, "");
        JsonElement? pcCard = null;
        bool pcUp = false;
        for (int i = 0; i < 100 && !pcUp; i++)
        {
            pcCard = await owner.Json($"/api/things/{pcId}");
            JsonElement[] pcProps = pcCard?.GetProperty("properties").EnumerateArray().ToArray() ?? [];
            // up: online, its values reported, and a PING had (the card's signal comes with it)
            pcUp = pcCard?.GetProperty("thing").GetProperty("online").GetBoolean() == true && pcCard?.GetProperty("thing").GetProperty("rssi").ToString() == "-58" &&
                pcProps.Any(p => p.GetProperty("driver").GetString() == "dht1" && p.GetProperty("name").GetString() == "temperature" &&
                    p.GetProperty("value").ValueKind == JsonValueKind.String) &&
                pcProps.Any(p => p.GetProperty("driver").GetString() == "relay1" && p.GetProperty("name").GetString() == "on" &&
                    p.GetProperty("value").GetString() == "false");
            if (!pcUp)
            {
                await Task.Delay(200);
            }
        }

        bool pcOnBoard = (await owner.Json($"/api/things/{pcId}/wiring"))?.GetProperty("onBoard").GetBoolean() == true;
        Check("owlpc: the C board is welcomed, takes its wiring by a transfer, declares its devices' values and reports them",
            pcUp && pcOnBoard && pcCard?.GetProperty("thing").GetProperty("chip").GetString() == "esp32" &&
            pcCard?.GetProperty("thing").GetProperty("firmware").GetString() == "0.1.0" && pcCard?.GetProperty("thing").GetProperty("rssi").ToString() == "-58",
            $"on board {pcOnBoard}; it said: {SaidSoFar(pcSaid)}; card {pcCard}");

        HttpResponseMessage pcWish = await owner.Send(HttpMethod.Put, $"/api/things/{pcId}/properties/relay1/on", new { value = "true" });
        bool pcWishDone = false;
        for (int i = 0; i < 50 && !pcWishDone; i++)
        {
            pcWishDone = (await owner.Json($"/api/things/{pcId}"))?.GetProperty("properties").EnumerateArray()
                .Any(p => p.GetProperty("driver").GetString() == "relay1" && p.GetProperty("name").GetString() == "on" && p.GetProperty("value").GetString() == "true") == true;
            if (!pcWishDone)
            {
                await Task.Delay(200);
            }
        }

        Check("owlpc: a wish set in the panel reaches the C board at once, and its next report says it done",
            pcWish.StatusCode == HttpStatusCode.OK && pcWishDone && await Said(pcSaid, "wish: relay1.on", TimeSpan.FromSeconds(1)) is not null,
            $"{(int)pcWish.StatusCode}; it said: {SaidSoFar(pcSaid)}");

        // What the panel shows as the display's PNG is, pixel for pixel, what the C board made of the frames
        // (the clock may move on a minute meanwhile: asked again then).
        bool pcSame = false;
        string pcPictureNote = "no frame for lcd1";
        for (int i = 0; i < 100 && !pcSame; i++)
        {
            string? frameLine = await Said(pcSaid, "frame for lcd1:", TimeSpan.Zero);
            JsonElement? pcScreen = (await owner.Json("/api/screens"))?.EnumerateArray().FirstOrDefault(s => s.GetProperty("thingId").GetString() == pcId);
            string picture = pcScreen?.ValueKind == JsonValueKind.Object ? pcScreen.Value.GetProperty("picture").GetString() ?? "" : "";
            if (frameLine is not null && picture.Length == 8 && frameLine.Contains($"frame {picture},"))
            {
                byte[] pcPng = await (await owner.Get($"/api/things/{pcId}/screens/lcd1/picture.png")).Content.ReadAsByteArrayAsync();
                (pcSame, pcPictureNote) = SamePicture(pcPng, Path.Combine(pcOut, "lcd1.bmp"));
            }

            if (!pcSame)
            {
                await Task.Delay(200);
            }
        }

        Check("owlpc: its display's picture comes by a transfer, and what the C board shows is, pixel for pixel, the panel's PNG", pcSame,
            $"{pcPictureNote}; it said: {SaidSoFar(pcSaid)}");

        string? pcSummary = await StopPcBoard(pc, pcSaid);
        string pcEnd = "";
        for (int i = 0; i < 50 && pcEnd != "bye"; i++)
        {
            pcEnd = (await owner.Json($"/api/things/{pcId}/links?days=1"))?.GetProperty("links")[0].GetProperty("endReason").GetString() ?? "";
            if (pcEnd != "bye")
            {
                await Task.Delay(100);
            }
        }

        Check("owlpc: its input closed, the C board says goodbye -> its link ends as bye; its count: one welcome, no restart, the wish",
            pcEnd == "bye" && Counted(pcSummary, "welcomes") == 1 && Counted(pcSummary, "restarts") == 0 && Counted(pcSummary, "wishes") == 1 &&
            Counted(pcSummary, "wirings") == 1 && Counted(pcSummary, "frames") >= 1, $"link ended {pcEnd}; {pcSummary ?? "no summary"}");

        // Again with 15 in 100 packets lost both ways: the same wiring and a picture, by sending again.
        (Process lossy, List<string> lossySaid) = StartPcBoard(pcFolder, pcOut, pcLine, "0.15");
        string? lossyFrame = await Said(lossySaid, "frame for lcd1:", TimeSpan.FromSeconds(60));
        string? lossySummary = await StopPcBoard(lossy, lossySaid);
        Check("owlpc: with 15 in 100 packets lost both ways the C board still gets its wiring and a picture, sending again",
            lossyFrame is not null && Counted(lossySummary, "welcomes") >= 1 && Counted(lossySummary, "wirings") >= 1 &&
            Counted(lossySummary, "frames") >= 1 && Counted(lossySummary, "retries") >= 1, $"{lossySummary ?? "no summary"}; it said: {SaidSoFar(lossySaid)}");

        // Built with its screen (docs/PROTOCOL.md 8): the C board draws lcd1 itself - the clock - and the server sends it no frame,
        // only the screen's settings when they change (another time zone); laid out again, the server's frames once more.
        HttpResponseMessage builtBin = await owner.Get($"/api/things/{pcId}/screens/lcd1/built.bin");
        byte[] builtBytes = await builtBin.Content.ReadAsByteArrayAsync();
        HttpResponseMessage builtHeader = await owner.Get($"/api/things/{pcId}/screens/build.h");
        string header = await builtHeader.Content.ReadAsStringAsync();
        HttpResponseMessage builtNone = await owner.Get($"/api/things/{pcId}/screens/dht1/built.bin");
        Check("owlpc: its screen as a firmware holds it -> the blob, the header of its screens; a sensor has none -> 404",
            builtBin.StatusCode == HttpStatusCode.OK && builtBytes.Length > 20 && builtBytes[0] == 1 && builtHeader.StatusCode == HttpStatusCode.OK &&
            header.Contains("#define OWL_BUILT_SCREENS 1") && (int)builtNone.StatusCode == 404,
            $"{(int)builtBin.StatusCode} {builtBytes.Length} bytes; {(int)builtHeader.StatusCode}; {(int)builtNone.StatusCode}");
        string screenFile = Path.Combine(pcOut, "lcd1.bin");
        await File.WriteAllBytesAsync(screenFile, builtBytes);
        File.Delete(Path.Combine(pcOut, "lcd1.bmp"));
        (Process own, List<string> ownSaid) = StartPcBoard(pcFolder, pcOut, pcLine, "", screenFile);
        string? ownDrawn = await Said(ownSaid, "screen for lcd1:", TimeSpan.FromSeconds(30));
        JsonElement? ownView = null;
        for (int i = 0; i < 100; i++)
        {
            ownView = (await owner.Json("/api/screens"))?.EnumerateArray().FirstOrDefault(s => s.GetProperty("thingId").GetString() == pcId);
            if (ownView?.ValueKind == JsonValueKind.Object && ownView.Value.GetProperty("drawnBy").GetString() == "controller" &&
                ownView.Value.GetProperty("state").GetString() == "shown")
            {
                break;
            }

            await Task.Delay(200);
        }

        Check("owlpc: built with its screen it draws lcd1 itself, 320 x 240, and the panel says the controller draws it",
            ownDrawn is not null && ownDrawn.Contains("320x240") && File.Exists(Path.Combine(pcOut, "lcd1.bmp")) &&
            ownView?.GetProperty("drawnBy").GetString() == "controller" && ownView?.GetProperty("state").GetString() == "shown",
            $"{ownDrawn ?? "no picture"}; view {ownView}; it said: {SaidSoFar(ownSaid)}");
        // a zone this server knows, an hour or more east of UTC all year (its offsets are in minutes): not the UTC clock's settings
        string away = (await owner.Json("/api/screens/zones"))?.EnumerateArray()
            .FirstOrDefault(z => z.GetProperty("january").GetInt32() >= 60 && z.GetProperty("july").GetInt32() >= 60) is { ValueKind: JsonValueKind.Object } far
            ? far.GetProperty("id").GetString() ?? "UTC"
            : "UTC";
        HttpResponseMessage otherZone = await owner.Send(HttpMethod.Put, $"/api/things/{pcId}/screens/lcd1", new { dashboardId = (Guid?)null, timeZone = away });
        string? ownSettings = await Said(ownSaid, "screen settings for lcd1 kept:", TimeSpan.FromSeconds(30));
        Check("owlpc: another time zone -> the screen's new settings come by a transfer, and no frame",
            otherZone.StatusCode == HttpStatusCode.OK && ownSettings is not null && await Said(ownSaid, "frame for lcd1:", TimeSpan.Zero) is null,
            $"{away}: {(int)otherZone.StatusCode}; it said: {SaidSoFar(ownSaid)}");
        HttpResponseMessage pcDash = await owner.Post("/api/dashboards", new { name = "PC board" });
        string pcDashId = (await Body(pcDash))?.GetProperty("id").GetString() ?? "";
        await owner.Send(HttpMethod.Put, $"/api/dashboards/{pcDashId}", new
        {
            name = "PC board",
            columns = 2,
            tiles = new object[] { new { kind = "value", x = 0, y = 0, w = 2, h = 1, thing = pcId, driver = "dht1", name = "temperature" } },
        });
        await owner.Send(HttpMethod.Put, $"/api/things/{pcId}/screens/lcd1", new { dashboardId = pcDashId, timeZone = away });
        string? serverDraws = await Said(ownSaid, "the server draws lcd1 now", TimeSpan.FromSeconds(30));
        string? laidOutFrame = await Said(ownSaid, "frame for lcd1:", TimeSpan.FromSeconds(30));
        JsonElement? laidOut = null;
        for (int i = 0; i < 100; i++)
        {
            laidOut = (await owner.Json("/api/screens"))?.EnumerateArray().FirstOrDefault(s => s.GetProperty("thingId").GetString() == pcId);
            if (laidOut?.ValueKind == JsonValueKind.Object && laidOut.Value.GetProperty("drawnBy").GetString() == "server" && laidOut.Value.GetProperty("rebuild").GetBoolean())
            {
                break;
            }

            await Task.Delay(200);
        }

        string? ownSummary = await StopPcBoard(own, ownSaid);
        Check("owlpc: laid out again -> the server draws lcd1, by frames, and the panel says its firmware holds an older layout",
            serverDraws is not null && laidOutFrame is not null && laidOut?.GetProperty("drawnBy").GetString() == "server" &&
            laidOut?.GetProperty("rebuild").GetBoolean() == true && Counted(ownSummary, "screens") >= 1 && Counted(ownSummary, "drawn") >= 1,
            $"view {laidOut}; {ownSummary ?? "no summary"}; it said: {SaidSoFar(ownSaid)}");

        // Built with a screen of another controller's value and a graph (docs/PROTOCOL.md 8.2, 8.3): the C board draws lcd1 itself, and
        // the server sends it what only the server knows - the UDP board's temperature, offline since it said goodbye, and the histories.
        HttpResponseMessage newsDash = await owner.Post("/api/dashboards", new { name = "PC and UDP" });
        string newsDashId = (await Body(newsDash))?.GetProperty("id").GetString() ?? "";
        object[] newsTiles =
        [
            new { kind = "value", x = 0, y = 0, w = 1, h = 1, thing = pcId, driver = "dht1", name = "temperature" },
            new { kind = "value", x = 1, y = 0, w = 1, h = 1, thing = udpId, driver = "dht1", name = "temperature" },
            new { kind = "graph", x = 0, y = 1, w = 2, h = 1, thing = pcId, driver = "dht1", name = "temperature", hours = 6 },
        ];
        await owner.Send(HttpMethod.Put, $"/api/dashboards/{newsDashId}", new { name = "PC and UDP", columns = 2, tiles = newsTiles });
        await owner.Send(HttpMethod.Put, $"/api/things/{pcId}/screens/lcd1", new { dashboardId = newsDashId, timeZone = away });
        byte[] newsBin = await (await owner.Get($"/api/things/{pcId}/screens/lcd1/built.bin")).Content.ReadAsByteArrayAsync();
        await File.WriteAllBytesAsync(screenFile, newsBin);
        // The screen editor's draft of lcd1 (docs/ARCHITECTURE.md 11.4): the screen as it would be laid out, for its twin, kept nowhere.
        // As saved, it is the screen as built.bin gives it; its firmware still holds the layout built before. On three columns, another.
        // From another address, as the builds above: the owner's requests a minute stay for the checks after.
        owner.Address = "203.0.113.13";
        HttpResponseMessage asSaved = await owner.Post($"/api/things/{pcId}/screens/lcd1/draft", new { name = "PC and UDP", columns = 2, tiles = newsTiles });
        JsonElement? draft = await Body(asSaved);
        HttpResponseMessage anew = await owner.Post($"/api/things/{pcId}/screens/lcd1/draft", new { name = "PC and UDP", columns = 3, tiles = newsTiles });
        JsonElement? draftAnew = await Body(anew);
        HttpResponseMessage othersDraft = await fresh.Post($"/api/things/{pcId}/screens/lcd1/draft", new { name = "PC and UDP", columns = 2, tiles = newsTiles });
        JsonElement? keptDash = await owner.Json($"/api/dashboards/{newsDashId}");
        owner.Address = "203.0.113.10";
        string draftWords = asSaved.StatusCode == HttpStatusCode.OK ? "" : draft?.ToString() ?? "";
        bool draftRead = asSaved.StatusCode == HttpStatusCode.OK && draft?.ValueKind == JsonValueKind.Object;
        byte[] draftScreen = draftRead ? draft!.Value.GetProperty("screen").GetBytesFromBase64() : [];
        string draftLayout = draftRead ? draft!.Value.GetProperty("layout").GetString() ?? "" : "";
        string draftHeld = draftRead ? draft!.Value.GetProperty("held").GetString() ?? "" : "";
        string anewLayout = anew.StatusCode == HttpStatusCode.OK ? draftAnew?.GetProperty("layout").GetString() ?? "" : "";
        Check("owlpc: a draft of lcd1's screen as saved -> as built.bin gives it, its firmware holding the layout built before; on 3 columns " +
              "another layout; another person's -> 404; the dashboard kept as it was",
            draftScreen.SequenceEqual(newsBin) && draftLayout.Length == 8 && draftHeld.Length == 8 && draftHeld != draftLayout &&
            anewLayout.Length == 8 && anewLayout != draftLayout && (int)othersDraft.StatusCode == 404 &&
            keptDash?.GetProperty("columns").GetInt32() == 2 && keptDash?.GetProperty("tiles").GetArrayLength() == 3,
            $"{(int)asSaved.StatusCode} {draftWords}: screen {draftScreen.Length} B of {newsBin.Length}, layout '{draftLayout}', held '{draftHeld}'; " +
            $"3 columns {(int)anew.StatusCode} '{anewLayout}'; another person's {(int)othersDraft.StatusCode}");
        (Process withNews, List<string> newsSaid) = StartPcBoard(pcFolder, pcOut, pcLine, "", screenFile);
        string? newsValues = await Said(newsSaid, "screen values for lcd1 kept:", TimeSpan.FromSeconds(30));
        string? newsHistories = await Said(newsSaid, "screen histories for lcd1 kept:", TimeSpan.FromSeconds(30));
        string? newsDrawn = null;
        for (int i = 0; i < 50 && newsDrawn is null; i++)
        {
            // drawn again once they came: a picture said after them
            lock (newsSaid)
            {
                int came = newsSaid.FindLastIndex(s => s.StartsWith("screen histories for lcd1 kept:", StringComparison.Ordinal));
                newsDrawn = came >= 0 ? newsSaid.Skip(came + 1).FirstOrDefault(s => s.StartsWith("screen for lcd1:", StringComparison.Ordinal)) : null;
            }

            if (newsDrawn is null)
            {
                await Task.Delay(200);
            }
        }

        bool newsFramed = await Said(newsSaid, "frame for lcd1:", TimeSpan.Zero) is not null;
        string? newsSummary = await StopPcBoard(withNews, newsSaid);
        Check("owlpc: built with another controller's value and a graph -> it draws lcd1 itself; the server sends it that value and the histories, no frame",
            newsBin.Length > 20 && newsValues?.Contains(": 1 of other controllers") == true && newsHistories is not null && newsDrawn is not null &&
            !newsFramed && Counted(newsSummary, "frames") == 0,
            $"{newsValues ?? "no values"}; {newsHistories ?? "no histories"}; {newsSummary ?? "no summary"}; it said: {SaidSoFar(newsSaid)}");

        // The panel's twin of lcd1 (docs/ARCHITECTURE.md 11.3): the bytes the C board has - the screen as built.bin gives it, the other
        // controller's value and the histories - with its own values as the server heard them, and the version the panel reads it by.
        // its own values: those of the controller's page, as many and the same (its readings may not have come yet: its sys values have).
        // The board's last report may still be being saved between the two reads: both are read again until they agree, 5 times at most.
        string OwnValues(JsonElement list) => string.Join(" ", list.EnumerateArray()
            .Select(p => p.GetProperty("driver").GetString() + "." + p.GetProperty("name").GetString() + "=" + p.GetProperty("value").GetString()).Order());
        JsonElement? twin = null;
        bool twinRead = false;
        string pageOwn = "";
        bool twinOwn = false;
        for (int i = 0; i < 5 && !twinOwn; i++)
        {
            if (i > 0)
            {
                await Task.Delay(400);
            }

            twin = await owner.Json($"/api/things/{pcId}/screens/lcd1/twin");
            twinRead = twin?.ValueKind == JsonValueKind.Object;
            JsonElement? pcPage = await owner.Json($"/api/things/{pcId}");
            pageOwn = pcPage?.ValueKind == JsonValueKind.Object ? OwnValues(pcPage.Value.GetProperty("properties")) : "";
            twinOwn = twinRead && pageOwn.Length > 0 && OwnValues(twin!.Value.GetProperty("properties")) == pageOwn;
        }

        byte[] twinScreen = twinRead ? twin!.Value.GetProperty("screen").GetBytesFromBase64() : [];
        byte[] twinValues = twinRead ? twin!.Value.GetProperty("values").GetBytesFromBase64() : [];
        byte[] twinHistories = twinRead ? twin!.Value.GetProperty("histories").GetBytesFromBase64() : [];
        JsonElement twinView = (await owner.Json("/api/screens"))?.EnumerateArray()
            .FirstOrDefault(v => v.GetProperty("thingId").GetString() == pcId && v.GetProperty("device").GetString() == "lcd1") ?? default;
        string twinKey = twinView.ValueKind == JsonValueKind.Object ? twinView.GetProperty("twin").GetString() ?? "" : "";
        HttpResponseMessage twinNone = await owner.Get($"/api/things/{pcId}/screens/dht1/twin");
        Check("owlpc: lcd1's twin for the panel -> the screen as built.bin gives it, the other value, the histories, its own values; dht1 has none",
            twinScreen.SequenceEqual(newsBin) && twinValues.Length > 6 && twinHistories.Length > 6 && twinOwn && twinKey.Split('-').Length == 5 &&
            twinNone.StatusCode == HttpStatusCode.NotFound,
            $"screen {twinScreen.Length} B of {newsBin.Length}, values {twinValues.Length} B, histories {twinHistories.Length} B, own {twinOwn}, " +
            $"version '{twinKey}', dht1 {(int)twinNone.StatusCode}; the page's own values: {pageOwn}");
        // A firmware over the air (docs/PROTOCOL.md 12): the PC board, given this server's signer, takes a build of its firmware into a
        // file as a board its other app slot, restarts into it and comes back with it - running; with --ota-back it comes back with the
        // one it had - went back. Without --ota it takes none: its HELLO says no signer, and the server sends none. All of it from
        // an address of its own, every half second at most: the owner's requests a minute stay for the checks after.
        string signer = pcEnrolled?.GetProperty("signer").GetString() ?? "";
        owner.Address = "203.0.113.14";
        HttpResponseMessage otaAsked = await owner.Post($"/api/things/{pcId}/builds", new { });
        string otaBuild = (await Body(otaAsked))?.GetProperty("id").GetString() ?? "";
        JsonElement? otaBuilt = null;
        for (int i = 0; i < 300; i++)
        {
            otaBuilt = await owner.Json($"/api/builds/{otaBuild}");
            if (otaBuilt?.GetProperty("state").GetString() is "done" or "failed")
            {
                break;
            }

            await Task.Delay(100);
        }

        string otaVersion = otaBuilt?.GetProperty("version").GetString() ?? "";
        byte[] otaApp = await (await owner.Get($"/api/builds/{otaBuild}/owlos.bin")).Content.ReadAsByteArrayAsync();
        string otaFile = Path.Combine(pcOut, "ota.bin");
        File.Delete(otaFile);
        // Until the builds list says what is wanted of its controller: the panel's view of a board that came back
        async Task<JsonElement?> BuildsUntil(Func<JsonElement, bool> wanted)
        {
            JsonElement? list = null;
            for (int i = 0; i < 60; i++)
            {
                list = await owner.Json($"/api/things/{pcId}/builds");
                if (list?.ValueKind == JsonValueKind.Object && wanted(list.Value))
                {
                    break;
                }

                await Task.Delay(500);
            }

            return list;
        }

        static string StateOf(JsonElement list) =>
            list.GetProperty("update").ValueKind == JsonValueKind.Object ? list.GetProperty("update").GetProperty("state").GetString() ?? "" : "";

        (Process air, List<string> airSaid) = StartPcBoard(pcFolder, pcOut, pcLine, "", "", ["--signer", signer, "--ota", otaFile]);
        JsonElement? airUp = await BuildsUntil(l => l.GetProperty("air").GetBoolean());
        HttpResponseMessage otaSend = await owner.Post($"/api/builds/{otaBuild}/send", new { });
        JsonElement? otaSent = await Body(otaSend);
        HttpResponseMessage othersSend = await fresh.Post($"/api/builds/{otaBuild}/send", new { });
        string? otaKept = await Said(airSaid, "firmware over the air: kept", TimeSpan.FromSeconds(30));
        string? otaRestarted = await Said(airSaid, "restarted into firmware", TimeSpan.FromSeconds(30));
        JsonElement? otaRan = await BuildsUntil(l => StateOf(l) is "running" or "went_back" or "refused" or "failed");
        byte[] otaWritten = File.Exists(otaFile) ? await File.ReadAllBytesAsync(otaFile) : [];
        string otaFirmware = (await owner.Json($"/api/things/{pcId}"))?.GetProperty("thing").GetProperty("firmware").GetString() ?? "";
        HttpResponseMessage otaAgain = await owner.Post($"/api/builds/{otaBuild}/send", new { });
        string? airSummary = await StopPcBoard(air, airSaid);
        JsonElement otaUpdate = otaRan?.ValueKind == JsonValueKind.Object ? otaRan.Value.GetProperty("update") : default;
        Check("owlpc: given this server's signer, a build sent over the air -> it takes it signed, whole, restarts into it and comes back with it: " +
              "running; another person's -> 404; again -> 409, it runs it",
            signer.Length == 22 && airUp?.GetProperty("signer").GetString() == signer && airUp?.GetProperty("air").GetBoolean() == true &&
            otaSend.StatusCode == HttpStatusCode.OK && otaSent?.GetProperty("state").GetString() == "waiting" && (int)othersSend.StatusCode == 404 &&
            otaKept?.Contains($"firmware {otaVersion}") == true && otaRestarted?.Contains(otaVersion) == true &&
            otaUpdate.ValueKind == JsonValueKind.Object && otaUpdate.GetProperty("state").GetString() == "running" &&
            otaUpdate.GetProperty("sent").GetInt64() == otaApp.Length && otaApp.Length > 80 && otaWritten.SequenceEqual(otaApp) &&
            otaFirmware == otaVersion && (int)otaAgain.StatusCode == 409 && Counted(airSummary, "firmwares") == 1,
            $"signer '{signer}', {(int)otaSend.StatusCode} {otaSent}, another's {(int)othersSend.StatusCode}; {otaKept ?? "not kept"}; " +
            $"{otaRestarted ?? "no restart"}; {otaRan}; {otaWritten.Length} B of {otaApp.Length}; firmware '{otaFirmware}' of '{otaVersion}'; " +
            $"again {(int)otaAgain.StatusCode}; {airSummary ?? "no summary"}; it said: {SaidSoFar(airSaid)}");

        (Process back, List<string> backSaid) = StartPcBoard(pcFolder, pcOut, pcLine, "", "", ["--signer", signer, "--ota", otaFile, "--ota-back"]);
        string backFirmware = "";                                // up again: it says the firmware it was built with
        for (int i = 0; i < 60 && (backFirmware.Length == 0 || backFirmware == otaVersion); i++)
        {
            await Task.Delay(500);
            backFirmware = (await owner.Json($"/api/things/{pcId}"))?.GetProperty("thing").GetProperty("firmware").GetString() ?? "";
        }

        HttpResponseMessage backSend = await owner.Post($"/api/builds/{otaBuild}/send", new { });
        string? backSaidIt = await Said(backSaid, $"the new firmware {otaVersion} did not", TimeSpan.FromSeconds(30));
        JsonElement? wentBack = await BuildsUntil(l => StateOf(l) is "went_back" or "running" or "refused" or "failed");
        string? backSummary = await StopPcBoard(back, backSaid);
        JsonElement backUpdate = wentBack?.ValueKind == JsonValueKind.Object ? wentBack.Value.GetProperty("update") : default;
        Check("owlpc: one that does not reach its server -> it comes back with the firmware it had, and the update went back",
            backFirmware == "0.1.0" && backSend.StatusCode == HttpStatusCode.OK && backSaidIt?.Contains($"back to {backFirmware}") == true &&
            backUpdate.ValueKind == JsonValueKind.Object && backUpdate.GetProperty("state").GetString() == "went_back" &&
            backUpdate.GetProperty("words").GetString()?.Contains(backFirmware) == true && Counted(backSummary, "firmwares") == 1,
            $"firmware '{backFirmware}', {(int)backSend.StatusCode}; {backSaidIt ?? "said nothing of it"}; {wentBack}; {backSummary ?? "no summary"}; " +
            $"it said: {SaidSoFar(backSaid)}");

        (Process plain, List<string> plainSaid) = StartPcBoard(pcFolder, pcOut, pcLine, "");
        JsonElement? plainUp = await BuildsUntil(l => !l.GetProperty("air").GetBoolean());
        HttpResponseMessage plainSend = await owner.Post($"/api/builds/{otaBuild}/send", new { });
        string plainWhy = await plainSend.Content.ReadAsStringAsync();
        await StopPcBoard(plain, plainSaid);
        Check("owlpc: without --ota it takes no firmware over the air: its HELLO says no signer, and sending it one -> 409 conflict, why",
            plainUp?.GetProperty("air").GetBoolean() == false && (int)plainSend.StatusCode == 409 && await Code(plainSend) == "conflict" &&
            plainWhy.Contains("over USB"),
            $"{plainUp}; {(int)plainSend.StatusCode} {plainWhy}");
        owner.Address = "203.0.113.10";

        await owner.Send(HttpMethod.Delete, $"/api/dashboards/{newsDashId}", null);
        await owner.Send(HttpMethod.Delete, $"/api/dashboards/{pcDashId}", null);
        HttpResponseMessage pcGone = await owner.Send(HttpMethod.Delete, $"/api/things/{pcId}", null);
        Check("owlpc: its controller deleted", pcGone.StatusCode == HttpStatusCode.OK, $"{(int)pcGone.StatusCode}");
    }

    // The panel's own reads: the list's strips and cards, a controller's series.
    int thingCount = (await owner.Json("/api/things"))?.GetArrayLength() ?? -1;
    JsonElement? strips = await owner.Json("/api/things/strips?hours=24");
    JsonElement? udpStrip = strips?.EnumerateArray().FirstOrDefault(s => s.GetProperty("thing").GetString() == udpId);
    JsonElement[] spans = udpStrip?.ValueKind == JsonValueKind.Object ? udpStrip.Value.GetProperty("spans").EnumerateArray().ToArray() : [];
    Check("strips: one per controller; the UDP board's two links, the newest after a restart it chose (no fault), offline now",
        strips?.GetArrayLength() == thingCount && udpStrip?.GetProperty("online").GetBoolean() == false && spans.Length == 2 &&
        spans[1].GetProperty("restarted").GetBoolean() && !spans[1].GetProperty("fault").GetBoolean(), strips?.ToString() ?? "");
    HttpResponseMessage noStripHours = await owner.Get("/api/things/strips?hours=0");
    Check("strips: 0 hours -> 400 bad_request", (int)noStripHours.StatusCode == 400 && await Code(noStripHours) == "bad_request");
    JsonElement? cards = await owner.Json("/api/things/cards");
    JsonElement? httpCard = cards?.EnumerateArray().FirstOrDefault(c => c.GetProperty("thing").GetProperty("id").GetString() == thingId);
    Check("cards: one per controller, each with its values (the HTTP board's temperature now 21.9)",
        cards?.GetArrayLength() == thingCount && httpCard?.ValueKind == JsonValueKind.Object &&
        httpCard.Value.GetProperty("properties").EnumerateArray().Any(p => p.GetProperty("name").GetString() == "temperature" && p.GetProperty("value").GetString() == "21.9"),
        cards?.ToString() ?? "");
    JsonElement? series = await owner.Json($"/api/things/{thingId}/series?hours=1&points=60");
    JsonElement[] lines = series?.EnumerateArray().ToArray() ?? [];
    JsonElement[] temps = lines.FirstOrDefault(l => l.GetProperty("name").GetString() == "temperature").ValueKind == JsonValueKind.Object
        ? lines.First(l => l.GetProperty("name").GetString() == "temperature").GetProperty("points").EnumerateArray().ToArray() : [];
    Check("series: the numbers and the bools, no text; the temperature's steps hold its two readings, 21.5 to 21.7",
        lines.Length == 2 && lines.Any(l => l.GetProperty("driver").GetString() == "led" && l.GetProperty("type").GetString() == "bool") &&
        temps.Sum(p => p.GetProperty("count").GetInt32()) == 2 && temps.Min(p => p.GetProperty("min").GetDouble()) == 21.5 &&
        temps.Max(p => p.GetProperty("max").GetDouble()) == 21.7, series?.ToString() ?? "");
    HttpResponseMessage onePoint = await owner.Get($"/api/things/{thingId}/series?hours=1&points=1");
    HttpResponseMessage othersSeries = await fresh.Get($"/api/things/{thingId}/series");
    Check("series: 1 point -> 400 bad_request; another person's -> 404",
        (int)onePoint.StatusCode == 400 && await Code(onePoint) == "bad_request" && (int)othersSeries.StatusCode == 404);
    JsonElement? oneLine = await owner.Json($"/api/things/{thingId}/series?hours=2160&points=360&driver=bme280&name=temperature");
    JsonElement[] onePoints = oneLine?.EnumerateArray().FirstOrDefault().ValueKind == JsonValueKind.Object
        ? oneLine.Value[0].GetProperty("points").EnumerateArray().ToArray() : [];
    Check("series: one value alone over 90 days (the database counts the steps) - its two readings",
        oneLine?.GetArrayLength() == 1 && onePoints.Sum(p => p.GetProperty("count").GetInt32()) == 2, oneLine?.ToString() ?? "");

    // Dashboards (docs/ARCHITECTURE.md 7): a page of the person's own, of tiles on a grid.
    HttpResponseMessage newDash = await owner.Post("/api/dashboards", new { name = "  Rig page  " });
    JsonElement? dash = await Body(newDash);
    string dashId = dash?.GetProperty("id").GetString() ?? "";
    Check("dashboards: add one -> 201, its name trimmed, no tiles yet",
        (int)newDash.StatusCode == 201 && dash?.GetProperty("name").GetString() == "Rig page" && dash?.GetProperty("tiles").GetArrayLength() == 0);
    HttpResponseMessage savedDash = await owner.Send(HttpMethod.Put, $"/api/dashboards/{dashId}", new
    {
        name = "Rig page",
        columns = 4,
        tiles = new object[]
        {
            new { kind = "graph", x = 0, y = 1, w = 4, h = 2, thing = thingId, driver = "bme280", name = "temperature", hours = 24 },
            new { kind = "value", x = 0, y = 0, w = 1, h = 1, thing = thingId, driver = "bme280", name = "temperature" },
            new { kind = "switch", x = 1, y = 0, w = 1, h = 1, thing = thingId, driver = "led", name = "on" },
        },
    });
    JsonElement? savedBody = await Body(savedDash);
    Check("dashboards: save three tiles of my board's values -> 200, kept in reading order, three rows",
        savedDash.StatusCode == HttpStatusCode.OK && savedBody?.GetProperty("tiles").GetArrayLength() == 3 &&
        savedBody?.GetProperty("tiles")[0].GetProperty("kind").GetString() == "value" && savedBody?.GetProperty("rows").GetInt32() == 3,
        savedBody?.ToString() ?? $"{(int)savedDash.StatusCode}");
    HttpResponseMessage onTop = await owner.Send(HttpMethod.Put, $"/api/dashboards/{dashId}", new
    {
        name = "Rig page",
        columns = 4,
        tiles = new object[] { new { kind = "text", x = 0, y = 0, w = 2, h = 1, title = "One" }, new { kind = "text", x = 1, y = 0, w = 1, h = 1, title = "Two" } },
    });
    Check("dashboards: a tile on another -> 400 bad_dashboard", (int)onTop.StatusCode == 400 && await Code(onTop) == "bad_dashboard");
    JsonElement? dashAgain = await owner.Json($"/api/dashboards/{dashId}");
    Check("dashboards: a refused save keeps the dashboard as it was", dashAgain?.GetProperty("tiles").GetArrayLength() == 3);
    HttpResponseMessage othersDash = await fresh.Get($"/api/dashboards/{dashId}");
    HttpResponseMessage othersDashDelete = await fresh.Send(HttpMethod.Delete, $"/api/dashboards/{dashId}", null);
    Check("dashboards: another person's - read, delete -> 404", (int)othersDash.StatusCode == 404 && (int)othersDashDelete.StatusCode == 404);
    HttpResponseMessage dashGone = await owner.Send(HttpMethod.Delete, $"/api/dashboards/{dashId}", null);
    Check("dashboards: delete -> 200, then it is not found",
        dashGone.StatusCode == HttpStatusCode.OK && (int)(await owner.Get($"/api/dashboards/{dashId}")).StatusCode == 404);
    udpStop.Cancel();
    await udpBoard.DisposeAsync();

    HttpResponseMessage renamed = await owner.Send(HttpMethod.Patch, $"/api/things/{thingId}", new { name = "Kitchen" });
    Check("things: rename -> 200", renamed.StatusCode == HttpStatusCode.OK && (await owner.Json($"/api/things/{thingId}"))?.GetProperty("thing").GetProperty("name").GetString() == "Kitchen");
    JsonElement? newToken = await Body(await owner.Post($"/api/things/{thingId}/token", new { }));
    string thingToken2 = newToken?.GetProperty("token").GetString() ?? "";
    thingTokens.Add(thingToken2);
    HttpResponseMessage oldToken = await board.Post("/api/thing/report", Report("21.8", "true"));
    board.Bearer = thingToken2;
    HttpResponseMessage withNew = await board.Post("/api/thing/report", Report("21.8", "true"));
    Check("things: a new token -> the old one is refused at once, the new one reports",
        thingToken2.Length >= 40 && thingToken2 != thingToken && (int)oldToken.StatusCode == 401 && withNew.StatusCode == HttpStatusCode.OK);

    // A second board, deleted: its token is refused after.
    JsonElement? spare = await Body(await owner.Post("/api/things", new { name = "Spare" }));
    string spareId = spare?.GetProperty("thing").GetProperty("id").GetString() ?? "";
    string spareToken = spare?.GetProperty("token").GetString() ?? "";
    thingTokens.Add(spareToken);
    using (Browser spareBoard = new Browser(site, "203.0.113.52") { Bearer = spareToken })
    {
        Check("things: a second board reports", (await spareBoard.Post("/api/thing/report", Report("5", "false"))).StatusCode == HttpStatusCode.OK);
        HttpResponseMessage gone = await owner.Send(HttpMethod.Delete, $"/api/things/{spareId}", null);
        Check("things: delete -> 200, its token is refused after", gone.StatusCode == HttpStatusCode.OK &&
            (int)(await spareBoard.Post("/api/thing/report", Report("5", "false"))).StatusCode == 401);
    }

    // A body too big (Kestrel: 64 KB). Sent all at once, the server answers and closes without reading the rest,
    // so the client may lose the answer's words (HTTP allows it); announced first, the refusal comes whole, before the body.
    using (Browser big = new Browser(site, "203.0.113.40"))
    {
        HttpResponseMessage r = await big.Post("/api/auth/login", new { email, password = new string('x', 70_000) });
        Check("a 70 KB body -> 413", (int)r.StatusCode == 413, $"{(int)r.StatusCode}");
        big.ExpectContinue = true;
        HttpResponseMessage announced = await big.Post("/api/auth/login", new { email, password = new string('x', 70_000) });
        string refusal = await Code(announced);
        Check("a 70 KB body announced first (Expect: 100-continue) -> 413 too_big", (int)announced.StatusCode == 413 && refusal == "too_big",
            $"{(int)announced.StatusCode} {refusal}");
    }

    // Wrong passwords -> lockout -> the IP guard blocks the address.
    // Its own account: the lockout lasts 15 minutes, the owner is needed after this.
    const string attacker = "203.0.113.20";
    const string victim = "victim@rig.test";
    using (Browser v = new Browser(site, "203.0.113.15"))
    {
        await v.Post("/api/auth/register", new { email = victim, password = "the victim rig password", name = "Victim" });
    }

    using Browser bad = new Browser(site, attacker);
    List<string> codes = new List<string>();
    for (int i = 0; i < 12; i++)
    {
        HttpResponseMessage r = await bad.Post("/api/auth/login", new { email = victim, password = "wrong password " + i });
        codes.Add($"{(int)r.StatusCode}:{await Code(r)}");
        if ((int)r.StatusCode == 403)
        {
            break;
        }
    }

    Check("wrong passwords -> 401 bad_password, the 5th -> 423 locked",
        codes.Take(4).All(c => c == "401:bad_password") && codes.Count > 4 && codes[4] == "423:locked", string.Join(" ", codes));
    Check("then the IP guard blocks the address -> 403 blocked", codes.Last() == "403:blocked", $"after {codes.Count} tries");
    // 3 points a wrong password, 20 to block: the 7th crosses it, so the 8th is refused.
    Check("the block lands at once (the 8th try is refused)", codes.Count == 8 && codes[7] == "403:blocked");
    HttpResponseMessage page = await bad.Get("/");
    Check("a blocked address gets nothing, not even the page", (int)page.StatusCode == 403 && page.Headers.RetryAfter is not null);
    using (Browser bystander = new Browser(site, "203.0.113.21"))
    {
        Check("another address still gets the page", (await bystander.Get("/")).StatusCode == HttpStatusCode.OK);
    }

    // A restart: what PostgreSQL keeps holds. The guard writes its block after the request, unwaited for:
    // the rig waits for its word that the block is kept before it stops the server.
    {
        Check("the guard says the block is kept", await LogSays($"guard: {attacker} blocked until", 10_000));
        await StopServer();
        await StartServer();
        Check("after a restart the address is still blocked (kept in PostgreSQL)", (int)(await bad.Get("/")).StatusCode == 403);
        // The lockout counts per network: the stranger's wrong passwords locked the stranger out, not the person.
        using Browser elsewhere = new Browser(site, "203.0.113.22");
        HttpResponseMessage person = await elsewhere.Post("/api/auth/login", new { email = victim, password = "the victim rig password" });
        Check("the person signs in from another network: a stranger's wrong passwords lock the stranger out, not the person",
            person.StatusCode == HttpStatusCode.OK, $"{(int)person.StatusCode} {await Code(person)}");
        JsonElement? kept = await owner.Json($"/api/things/{thingId}");
        Check("after a restart the session, the thing and its three properties are there, no wish left",
            kept?.GetProperty("thing").GetProperty("name").GetString() == "Kitchen" && kept?.GetProperty("properties").GetArrayLength() == 3 &&
            kept.Value.GetProperty("properties").EnumerateArray().All(p => p.GetProperty("desired").ValueKind == JsonValueKind.Null), kept?.ToString() ?? "no card");
        Check("after a restart the board's new token still reports", (await board.Post("/api/thing/report", Report("22.0", "true"))).StatusCode == HttpStatusCode.OK);
    }

    // The admin API: 404 without the key, from a wrong address; works with key + TOTP.
    using (Browser nokey = new Browser(site))
    {
        Check("admin API without the key -> 404", (int)(await nokey.Get("/admin/api/users")).StatusCode == 404);
        nokey.Bearer = "wrong-key-wrong-key-wrong-key";
        Check("admin API with a wrong key -> 404", (int)(await nokey.Get("/admin/api/users")).StatusCode == 404);
    }

    using (Browser far = new Browser(site, "198.51.100.7") { Bearer = adminKey })
    {
        Check("admin API with the key from an address not in Admin:Allow -> 404", (int)(await far.Get("/admin/api/users")).StatusCode == 404);
    }

    using (Browser boardAtAdmin = new Browser(site) { Bearer = thingToken2 })
    {
        Check("admin API with a thing's token as the key -> 404", (int)(await boardAtAdmin.Get("/admin/api/users")).StatusCode == 404);
    }

    string ownerToken = owner.Cookie("owl_session") ?? "";
    using Browser admin = new Browser(site) { Bearer = adminKey };
    HttpResponseMessage noSession = await admin.Get("/admin/api/users");
    Check("admin API with the key but no admin session -> 401 not_signed_in", (int)noSession.StatusCode == 401 && await Code(noSession) == "not_signed_in");
    HttpResponseMessage noTotp = await admin.Post("/admin/api/login", new { email = adminEmail, password = adminPassword });
    Check("admin sign-in without a TOTP code -> 401 totp_required", (int)noTotp.StatusCode == 401 && await Code(noTotp) == "totp_required");
    HttpResponseMessage badTotp = await admin.Post("/admin/api/login", new { email = adminEmail, password = adminPassword, totp = "000000" == Now(secret) ? "111111" : "000000" });
    Check("admin sign-in with a wrong code -> 401 bad_totp", (int)badTotp.StatusCode == 401 && await Code(badTotp) == "bad_totp");
    long loginStep = Totp.StepOf(DateTimeOffset.UtcNow);
    HttpResponseMessage adminLogin = await admin.Post("/admin/api/login", new { email = adminEmail, password = adminPassword, totp = Now(secret) });
    JsonElement? adminLoginBody = await Body(adminLogin);
    Check("admin sign-in with e-mail, password and TOTP -> 200", adminLogin.StatusCode == HttpStatusCode.OK && adminLoginBody?.TryGetProperty("token", out _) == true);
    if (adminLoginBody?.TryGetProperty("token", out JsonElement tok) == true)
    {
        admin.AdminSession = tok.GetString();
    }

    HttpResponseMessage all = await admin.Get("/admin/api/users");
    string allText = await all.Content.ReadAsStringAsync();
    Check("admin: the users list shows no address (name, state, verified, created, last seen)",
        all.StatusCode == HttpStatusCode.OK && !allText.Contains('@') && allText.Contains("\"lastSeen\"") && allText.Contains("\"verified\""));
    JsonElement? users = await admin.Json("/admin/api/users?q=" + Uri.EscapeDataString(" Owner@Rig.test "));
    JsonElement? ownerRow = users?.ValueKind == JsonValueKind.Array && users.Value.GetArrayLength() == 1 ? users.Value[0] : null;
    Check("admin: a typed address finds its one account (hashed lookup)", ownerRow?.GetProperty("name").GetString() == "Captain Rig");
    HttpResponseMessage partial = await admin.Get("/admin/api/users?q=owner%40");
    Check("admin: part of an address finds nothing - addresses are not kept to be searched", (int)partial.StatusCode == 400 && await Code(partial) == "bad_email");
    using (Browser keyAndUser = new Browser(site) { Bearer = adminKey, AdminSession = ownerToken })
    {
        Check("auth roles: a person's session in the admin header -> 401 (the admin policy wants an admin session)",
            (int)(await keyAndUser.Get("/admin/api/users")).StatusCode == 401);
    }

    string ownerId = ownerRow?.GetProperty("id").GetString() ?? "";
    JsonElement? userCard = await admin.Json($"/admin/api/users/{ownerId}");
    Check("admin: a user's card has sessions and activity (a thing enrolled among it)", userCard?.GetProperty("activity").GetArrayLength() > 0 &&
        userCard?.GetProperty("sessions").ValueKind == JsonValueKind.Array && userCard.Value.GetProperty("activity").ToString().Contains("thing:enrolled"));
    JsonElement? stats = await admin.Json("/admin/api/stats");
    // Two things: the HTTP board (online, three properties) and the UDP board - nine properties, offline since its goodbye.
    Check("admin: stats - users, things (two, one online, twelve properties), per day",
        stats?.GetProperty("users").GetProperty("total").GetInt32() >= 2 && stats?.GetProperty("things").GetProperty("total").GetInt32() == 2 &&
        stats?.GetProperty("things").GetProperty("online").GetInt32() == 1 && stats?.GetProperty("things").GetProperty("properties").GetInt32() == 12 &&
        stats?.GetProperty("registrationsPerDay").GetArrayLength() >= 1, stats?.GetProperty("things").ToString() ?? "");
    JsonElement? prot = await admin.Json("/admin/api/protection");
    JsonElement? block = prot?.GetProperty("blocks").EnumerateArray().FirstOrDefault(b => b.GetProperty("target").GetString() == attacker);
    Check("admin: protection lists the blocked address and why", block?.ValueKind == JsonValueKind.Object && block?.GetProperty("reason").GetString()?.Contains("wrong_password") == true,
        block?.ValueKind == JsonValueKind.Object ? block.Value.GetProperty("reason").GetString() ?? "" : "");
    Check("admin: the boards' wrong tokens left no counter on their address",
        prot?.GetProperty("counters").EnumerateArray().Any(c => c.GetProperty("address").GetString() == "203.0.113.51") == false);
    if (block?.ValueKind == JsonValueKind.Object)
    {
        HttpResponseMessage lift = await admin.Send(HttpMethod.Delete, $"/admin/api/protection/blocks/{block.Value.GetProperty("id").GetString()}", null);
        Check("admin: lift the block -> the address gets the page again", lift.StatusCode == HttpStatusCode.OK && (await bad.Get("/")).StatusCode == HttpStatusCode.OK);
        // Its lockout came through the restart above: from the stranger's address the account stays locked, the right password too.
        HttpResponseMessage stillLocked = await bad.Post("/api/auth/login", new { email = victim, password = "the victim rig password" });
        Check("after a restart the account is still locked from the stranger's address, even for the right password (kept in PostgreSQL)",
            (int)stillLocked.StatusCode == 423 && await Code(stillLocked) == "locked", $"{(int)stillLocked.StatusCode}");
    }

    // A scanner: its probe answers a plain 404 and lands in the guard's journal; the admin blocks it by hand.
    const string scannerAddress = "203.0.113.31";
    using (Browser scanner = new Browser(site, scannerAddress))
    {
        scanner.UserAgent = "Mozilla/5.0 rig-scanner";
        HttpResponseMessage probe = await scanner.Get("/wp-login.php");
        Check("a scanner's path -> a plain 404", (int)probe.StatusCode == 404);
        JsonElement? seen = await admin.Json("/admin/api/protection");
        JsonElement? ev = seen?.GetProperty("recent").EnumerateArray().FirstOrDefault(e => e.GetProperty("address").GetString() == scannerAddress);
        Check("admin: the journal shows the probe - sign, path, agent",
            ev?.ValueKind == JsonValueKind.Object && ev.Value.GetProperty("sign").GetString() == "probe" &&
            ev.Value.GetProperty("where").GetString() == "GET /wp-login.php" && ev.Value.GetProperty("agent").GetString() == "Mozilla/5.0 rig-scanner",
            ev?.ValueKind == JsonValueKind.Object ? ev.Value.ToString() : "not in the journal");
        HttpResponseMessage byHand = await admin.Post("/admin/api/protection/blocks", new { address = scannerAddress, hours = 1, reason = "rig: a scanner" });
        Check("admin: block an address by hand -> it gets 403 at once", byHand.StatusCode == HttpStatusCode.OK && (int)(await scanner.Get("/")).StatusCode == 403);
        HttpResponseMessage own = await admin.Post("/admin/api/protection/blocks", new { address = "127.0.0.1", hours = 1, reason = "rig" });
        Check("admin: an address of the allow-list cannot be blocked -> 409", (int)own.StatusCode == 409);
        JsonElement? listed = (await admin.Json("/admin/api/protection"))?.GetProperty("blocks").EnumerateArray()
            .FirstOrDefault(b => b.GetProperty("target").GetString() == scannerAddress);
        if (listed?.ValueKind == JsonValueKind.Object)
        {
            await admin.Send(HttpMethod.Delete, $"/admin/api/protection/blocks/{listed.Value.GetProperty("id").GetString()}", null);
        }

        Check("admin: the by-hand block is listed (level 0) and lifts", listed?.ValueKind == JsonValueKind.Object &&
            listed.Value.GetProperty("level").GetInt32() == 0 && (await scanner.Get("/")).StatusCode == HttpStatusCode.OK);
    }

    HttpResponseMessage blk = await admin.Post($"/admin/api/users/{ownerId}/block", new { reason = "rig test" });
    HttpResponseMessage blockedLogin = await owner.Post("/api/auth/login", new { email, password = password3 });
    HttpResponseMessage blockedBoard = await board.Post("/api/thing/report", Report("22.1", "true"));
    Check("admin: block -> the person's sessions end, sign-in -> 403 blocked, and their board -> 403 blocked",
        blk.StatusCode == HttpStatusCode.OK && (int)(await owner.Get("/api/me")).StatusCode == 401 && (int)blockedLogin.StatusCode == 403 &&
        await Code(blockedLogin) == "blocked" && (int)blockedBoard.StatusCode == 403 && await Code(blockedBoard) == "blocked",
        $"board {(int)blockedBoard.StatusCode}");
    HttpResponseMessage unblk = await admin.Post($"/admin/api/users/{ownerId}/unblock", new { });
    HttpResponseMessage unblockedLogin = await owner.Post("/api/auth/login", new { email, password = password3 });
    Check("admin: unblock -> sign-in works again, and the board reports again", unblk.StatusCode == HttpStatusCode.OK &&
        unblockedLogin.StatusCode == HttpStatusCode.OK && (await board.Post("/api/thing/report", Report("22.1", "true"))).StatusCode == HttpStatusCode.OK);

    // Another admin, with a fresh code (the sign-in's step cannot be used twice).
    while (Totp.StepOf(DateTimeOffset.UtcNow) <= loginStep)
    {
        await Task.Delay(500);
    }

    HttpResponseMessage made = await admin.Post("/admin/api/admins", new { email = "fresh@rig.test", totp = Now(secret) });
    JsonElement? madeBody = await Body(made);
    Check("admin: make another admin with a fresh TOTP code -> its secret, once",
        made.StatusCode == HttpStatusCode.OK && madeBody?.GetProperty("otpauth").GetString()?.StartsWith("otpauth://totp/") == true);

    // Rate limit.
    using (Browser hammer = new Browser(site, "203.0.113.30"))
    {
        int first429 = -1;
        string code429 = "";
        for (int i = 1; i <= 40 && first429 < 0; i++)
        {
            HttpResponseMessage r = await hammer.Post("/api/auth/recover", new { email = $"n{i}@rig.test" });
            if ((int)r.StatusCode == 429)
            {
                first429 = i;
                code429 = await Code(r);
            }
        }

        Check("the strict rate limit answers 429 rate_limited", first429 > 0 && code429 == "rate_limited", $"at request {first429}");
    }

    // My data, whole: the export holds my dashboards and the firmware built and sent for me, and they go with the account.
    // The rig's other dashboards are deleted by now: this one stays to the end.
    HttpResponseMessage keptToTheEnd = await owner.Post("/api/dashboards", new { name = "Kept to the end" });
    JsonElement? exportAll = await owner.Json("/api/me/export");
    int Listed(string name) => exportAll?.TryGetProperty(name, out JsonElement a) == true && a.ValueKind == JsonValueKind.Array ? a.GetArrayLength() : -1;
    bool exportsKept = Listed("dashboards") >= 1 &&
                       exportAll?.GetProperty("dashboards").EnumerateArray().Any(d => d.GetProperty("name").GetString() == "Kept to the end") == true;
    Check("GET /api/me/export holds my dashboards, the firmware built for me and the firmware sent over the air",
        keptToTheEnd.StatusCode == HttpStatusCode.Created && exportsKept && Listed("builds") >= 1 && Listed("updates") >= 0,
        $"{(int)keptToTheEnd.StatusCode}: dashboards {Listed("dashboards")}, builds {Listed("builds")}, updates {Listed("updates")}");
    List<string> builtFor = exportAll?.GetProperty("builds").EnumerateArray().Select(b => b.GetProperty("id").GetString() ?? "").ToList() ?? [];
    string firmwareWork = Path.Combine(run, "firmware");

    // Delete my account: it takes its things.
    HttpResponseMessage del = await owner.Send(HttpMethod.Delete, "/api/me", new { password = password3 });
    HttpResponseMessage afterDel = await owner.Post("/api/auth/login", new { email, password = password3 });
    Check("delete my account -> 200, then sign-in -> 401", del.StatusCode == HttpStatusCode.OK && (int)afterDel.StatusCode == 401);
    Check("delete my account -> my board's token is refused", (int)(await board.Post("/api/thing/report", Report("22.2", "true"))).StatusCode == 401);
    {
        await using NpgsqlConnection c = new NpgsqlConnection(connection);
        await c.OpenAsync();
        List<string> left = new List<string>();
        foreach (string table in new[] { "things", "dashboards", "firmware_builds", "firmware_updates" })
        {
            await using NpgsqlCommand cmd = new NpgsqlCommand($"SELECT count(*) FROM {table} WHERE owner_id = @id", c);
            cmd.Parameters.AddWithValue("id", Guid.Parse(ownerId));
            long n = (long)(await cmd.ExecuteScalarAsync())!;
            if (n > 0)
            {
                left.Add($"{table} {n}");
            }
        }

        await using (NpgsqlCommand cmd = new NpgsqlCommand("SELECT count(*) FROM readings r WHERE NOT EXISTS (SELECT 1 FROM things t WHERE t.id = r.thing_id)", c))
        {
            long n = (long)(await cmd.ExecuteScalarAsync())!;
            if (n > 0)
            {
                left.Add($"readings of no thing {n}");
            }
        }

        List<string> logs = builtFor.Where(id => File.Exists(Path.Combine(firmwareWork, "logs", Guid.Parse(id).ToString("n") + ".txt"))).ToList();
        Check("delete my account -> my things and their readings, my dashboards, my builds and their logs, my updates are gone",
            left.Count == 0 && logs.Count == 0 && builtFor.Count >= 1, string.Join(", ", left.Concat(logs.Select(l => "log " + l))));
    }

    HttpResponseMessage adminLogout = await admin.Post("/admin/api/logout", new { });
    Check("admin sign-out -> the admin session ends", adminLogout.StatusCode == HttpStatusCode.OK && (int)(await admin.Get("/admin/api/users")).StatusCode == 401);

    // -- a restart with Admin:RequireTotp=false (one setting more) --
    config["Admin__RequireTotp"] = "false";
    await StopServer();
    int mark = log.Length;
    await StartServer();

    Check("RequireTotp=false: the server warns loudly at start", log.ToString()[mark..].Contains("WARNING: Admin:RequireTotp=false"));
    using (Browser nokey = new Browser(site))
    {
        Check("RequireTotp=false: the admin API is still 404 without the key", (int)(await nokey.Post("/admin/api/login", new { email = adminEmail, password = adminPassword })).StatusCode == 404);
    }

    using (Browser admin2 = new Browser(site) { Bearer = adminKey })
    {
        HttpResponseMessage a2 = await admin2.Post("/admin/api/login", new { email = adminEmail, password = adminPassword });
        JsonElement? a2Body = await Body(a2);
        if (a2Body?.TryGetProperty("token", out JsonElement t2) == true)
        {
            admin2.AdminSession = t2.GetString();
        }

        Check("RequireTotp=false: the admin signs in with e-mail and password only (key and allow-list still asked)",
            a2.StatusCode == HttpStatusCode.OK && (await admin2.Get("/admin/api/users")).StatusCode == HttpStatusCode.OK);

        // Who is in the admin: a second browser signs in; the first sees both, ends the second's session.
        using Browser admin3 = new Browser(site) { Bearer = adminKey };
        JsonElement? a3Body = await Body(await admin3.Post("/admin/api/login", new { email = adminEmail, password = adminPassword }));
        if (a3Body?.TryGetProperty("token", out JsonElement t3) == true)
        {
            admin3.AdminSession = t3.GetString();
        }

        JsonElement? who = await admin2.Json("/admin/api/admin-sessions");
        List<JsonElement> rows = who?.GetProperty("sessions").EnumerateArray().ToList() ?? [];
        Check("admin: admin-sessions lists both live admin sessions, this one marked current",
            rows.Count >= 2 && rows.Count(r => r.GetProperty("current").GetBoolean()) == 1, $"{rows.Count} sessions");
        List<JsonElement> signIns = who?.GetProperty("signIns").EnumerateArray().ToList() ?? [];
        Check("admin: the sign-ins to the admin are listed, the refused one (a wrong code, before the restart) too",
            signIns.Count(s => s.GetProperty("ok").GetBoolean()) >= 2 && signIns.Any(s => !s.GetProperty("ok").GetBoolean()),
            $"{signIns.Count} sign-ins");
        JsonElement otherAdmin = rows.FirstOrDefault(r => !r.GetProperty("current").GetBoolean());
        if (otherAdmin.ValueKind == JsonValueKind.Object)
        {
            HttpResponseMessage end = await admin2.Send(HttpMethod.Delete, $"/admin/api/admin-sessions/{otherAdmin.GetProperty("id").GetString()}", null);
            HttpResponseMessage outNow = await admin3.Get("/admin/api/users");
            Check("admin: end another admin session -> that browser is out at once (401)", end.StatusCode == HttpStatusCode.OK && (int)outNow.StatusCode == 401,
                $"{(int)end.StatusCode} then {(int)outNow.StatusCode}");
        }
        else
        {
            Check("admin: end another admin session -> that browser is out at once (401)", false, "no other session listed");
        }
    }

    // E-mail never stored (README.md 2), thing tokens never stored (README.md 6): every table read back.
    string[] typedAddresses = [email, victim, "fresh@rig.test", adminEmail, "weak@rig.test", "nobody@rig.test", "extra@rig.test"];
    {
        await using NpgsqlConnection c = new NpgsqlConnection(connection);
        await c.OpenAsync();
        List<string> columns = new List<string>();
        await using (NpgsqlCommand cmd = new NpgsqlCommand("SELECT table_name || '.' || column_name FROM information_schema.columns WHERE table_schema = 'public'", c))
        await using (NpgsqlDataReader r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                columns.Add(r.GetString(0));
            }
        }

        Check("e-mail never stored: users has email_key and no email column; no table has an email column",
            columns.Contains("users.email_key") && !columns.Any(x => x.EndsWith(".email") || x.EndsWith(".new_email")), string.Join(", ", columns.Where(x => x.Contains("email"))));
        Check("things keep a token_hash and no token column", columns.Contains("things.token_hash") && !columns.Contains("things.token"));
        int rows = 0;
        List<string> found = new List<string>();
        string[] tables = ["users", "sessions", "tokens", "identities", "activity", "bans", "admin_totp", "login_locks", "things", "thing_properties", "readings"];
        foreach (string table in tables)
        {
            await using NpgsqlCommand cmd = new NpgsqlCommand($"SELECT row_to_json(t)::text FROM {table} t", c);
            await using NpgsqlDataReader r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                rows++;
                string text = r.GetString(0);
                foreach (string a in typedAddresses)
                {
                    if (text.Contains(a, StringComparison.OrdinalIgnoreCase))
                    {
                        found.Add($"{table}: {a}");
                    }
                }

                foreach (string t in thingTokens)
                {
                    if (t.Length > 0 && text.Contains(t))
                    {
                        found.Add($"{table}: a thing's token");
                    }
                }
            }
        }

        Check("no row of any table holds an address typed in this run, or a thing's token", rows > 0 && found.Count == 0,
              found.Count > 0 ? string.Join("; ", found.Distinct()) : $"{rows} rows read");
        await using (NpgsqlCommand cmd = new NpgsqlCommand("SELECT count(*) FROM things", c))
        {
            Check("a deleted account's things are gone from the database", Convert.ToInt64(await cmd.ExecuteScalarAsync()) == 0);
        }

        // The admins' TOTP secrets are sealed (README.md 4): 49 bytes, version 1, and the base32 secret's bytes are not in them.
        List<byte[]> secrets = new List<byte[]>();
        await using (NpgsqlCommand cmd = new NpgsqlCommand("SELECT secret FROM admin_totp", c))
        await using (NpgsqlDataReader r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                secrets.Add((byte[])r[0]);
            }
        }

        byte[] bare = adminSecret.Length > 0 ? Totp.FromBase32(adminSecret) : [];
        Check("the admins' TOTP secrets are sealed in the database, the bare secret nowhere",
            secrets.Count > 0 && secrets.All(s => s.Length == 49 && s[0] == 1 && (bare.Length == 0 || s.AsSpan().IndexOf(bare) < 0)),
            $"{secrets.Count} secrets, lengths {string.Join(",", secrets.Select(s => s.Length))}");
    }

    string serverLog = log.ToString();
    Check("the server's log holds no person's address", !typedAddresses.Any(a => serverLog.Contains(a, StringComparison.OrdinalIgnoreCase)));
    Check("the server's log holds no thing's token", !thingTokens.Any(t => t.Length > 0 && serverLog.Contains(t)));
    Check("the pepper is never in the server's log", !serverLog.Contains(pepper));
    Check("nothing secret of the admin in the server's log", !serverLog.Contains(adminSecret));
}
catch (Exception e)
{
    Check("the flow ran to its end", false, $"{e.GetType().Name}: {e.Message}");
}
finally
{
    await StopServer();
    File.WriteAllText(Path.Combine(run, "server.log"), log.ToString());
}

int failed = results.Count(r => !r.Ok);
Console.WriteLine();
Console.WriteLine($"{results.Count - failed} passed, {failed} failed, {results.Count} checks (PostgreSQL); server log: {Path.Combine(run, "server.log")}");
return failed == 0 ? 0 : 1;

// -- helpers ----------------------------------------------------------------

// A stand-in for the firmware's sources and ESP-IDF in the run folder: its BUILD.BAT (build.sh off Windows)
// writes what ESP-IDF leaves in OWL_BDIR - project_description.json, flash_args and the parts - with the
// screens and the id the server gave it (OWL_BUILT) inside owlos.bin. That begins as an app's image does,
// as far as a board reads one: ESP-IDF's magic, esp_app_desc_t's at 32 and the version at 48 - 0.1.0, the
// stand-in's OWLOS_VERSION, and the id - so the PC board takes it over the air and says which it runs.
static void FakeFirmware(string run)
{
    string src = Path.Combine(run, "fw", "src");
    string idf = Path.Combine(run, "fw", "idf");
    Directory.CreateDirectory(Path.Combine(src, "components", "owl_proto", "include"));
    Directory.CreateDirectory(Path.Combine(src, "main"));
    Directory.CreateDirectory(Path.Combine(idf, "tools", "cmake"));
    File.WriteAllText(Path.Combine(src, "components", "owl_proto", "include", "owl_version.h"), "#pragma once\n#define OWLOS_VERSION \"0.1.0\"\n");
    File.WriteAllText(Path.Combine(src, "CMakeLists.txt"), "project(owlos)\n");
    File.WriteAllText(Path.Combine(src, "main", "main.c"), "int main(void) { return 0; }\n");
    File.WriteAllText(Path.Combine(idf, "export.bat"), "");
    File.WriteAllText(Path.Combine(idf, "export.sh"), "");
    File.WriteAllText(Path.Combine(idf, "tools", "cmake", "version.cmake"), "set(IDF_VERSION_MAJOR 5)\nset(IDF_VERSION_MINOR 5)\nset(IDF_VERSION_PATCH 0)\n");
    byte[] head = new byte[48];
    head[0] = 0xE9;                                            // ESP-IDF's image magic
    BitConverter.GetBytes(0xABCD5432u).CopyTo(head, 32);       // esp_app_desc_t's magic; its version follows, at 48
    File.WriteAllBytes(Path.Combine(src, "head.bin"), head);
    File.WriteAllBytes(Path.Combine(src, "zeros.bin"), new byte[32]);
    File.WriteAllText(Path.Combine(src, "BUILD.BAT"), string.Join("\r\n",
        "@echo off",
        "echo [1/2] Building C object for %~1 in %~dp0",
        "mkdir \"%OWL_BDIR%\\bootloader\" 2>nul",
        "mkdir \"%OWL_BDIR%\\partition_table\" 2>nul",
        "echo {\"target\": \"%~1\", \"project_version\": \"1\"} > \"%OWL_BDIR%\\project_description.json\"",
        "> \"%OWL_BDIR%\\flash_args\" echo --flash_mode dio --flash_freq 40m --flash_size 4MB",
        ">> \"%OWL_BDIR%\\flash_args\" echo 0x1000 bootloader/bootloader.bin",
        ">> \"%OWL_BDIR%\\flash_args\" echo 0x10000 owlos.bin",
        ">> \"%OWL_BDIR%\\flash_args\" echo 0x8000 partition_table/partition-table.bin",
        "for /f \"tokens=3\" %%I in ('findstr /b /c:\"#define OWL_BUILD_ID\" \"%OWL_BUILT%\\built_id.h\"') do set OWL_ID=%%~I",
        "<nul set /p \"=0.1.0+%OWL_ID%\" > \"%OWL_BDIR%\\version.txt\"",
        "copy /b \"%~dp0head.bin\" + \"%OWL_BDIR%\\version.txt\" + \"%~dp0zeros.bin\" + \"%OWL_BUILT%\\built_id.h\" + \"%OWL_BUILT%\\built_screens.h\" " +
        "\"%OWL_BDIR%\\owlos.bin\" >nul 2>nul",
        "> \"%OWL_BDIR%\\bootloader\\bootloader.bin\" echo boot",
        "> \"%OWL_BDIR%\\partition_table\\partition-table.bin\" echo table",
        "echo [2/2] Linking owlos.elf",
        ""));
    File.WriteAllText(Path.Combine(src, "build.sh"), string.Join("\n",
        "#!/usr/bin/env bash",
        "here=\"$(cd \"$(dirname \"$0\")\" && pwd)\"",
        "echo \"[1/2] Building C object for $1 in $here/\"",
        "mkdir -p \"$OWL_BDIR/bootloader\" \"$OWL_BDIR/partition_table\"",
        "printf '{\"target\": \"%s\", \"project_version\": \"1\"}\\n' \"$1\" > \"$OWL_BDIR/project_description.json\"",
        "printf -- '--flash_mode dio --flash_freq 40m --flash_size 4MB\\n0x1000 bootloader/bootloader.bin\\n0x10000 owlos.bin\\n" +
        "0x8000 partition_table/partition-table.bin\\n' > \"$OWL_BDIR/flash_args\"",
        "id=\"$(sed -n 's/^#define OWL_BUILD_ID \"\\(.*\\)\"/\\1/p' \"$OWL_BUILT/built_id.h\")\"",
        "{ cat \"$here/head.bin\"; printf '%s' \"0.1.0+$id\"; cat \"$here/zeros.bin\" \"$OWL_BUILT/built_id.h\" \"$OWL_BUILT/built_screens.h\"; } > \"$OWL_BDIR/owlos.bin\"",
        "echo boot > \"$OWL_BDIR/bootloader/bootloader.bin\"",
        "echo table > \"$OWL_BDIR/partition_table/partition-table.bin\"",
        "echo '[2/2] Linking owlos.elf'",
        ""));
}

async Task StartServer(string extra = "")
{
    ProcessStartInfo psi = ServerStart(extra);
    server = Process.Start(psi)!;
    server.OutputDataReceived += (_, e) =>
    {
        if (e.Data is not null)
        {
            lock (log)
            {
                log.AppendLine(e.Data);
            }
        }
    };
    server.ErrorDataReceived += (_, e) =>
    {
        if (e.Data is not null)
        {
            lock (log)
            {
                log.AppendLine("ERR " + e.Data);
            }
        }
    };
    server.BeginOutputReadLine();
    server.BeginErrorReadLine();
    using HttpClient http = new HttpClient();
    for (int i = 0; i < 120; i++)
    {
        if (server.HasExited)
        {
            throw new InvalidOperationException("the server stopped at start:\n" + log);
        }

        try
        {
            if ((await http.GetAsync(site + "/health")).IsSuccessStatusCode)
            {
                return;
            }
        }
        catch (HttpRequestException)
        {
            // not up yet
        }

        await Task.Delay(250);
    }

    await StopServer();                        // it never answered: not left running
    throw new TimeoutException("the server did not answer in 30 s:\n" + log);
}

// Whether the server's log has said this, within so many milliseconds.
async Task<bool> LogSays(string text, int ms)
{
    DateTime until = DateTime.UtcNow.AddMilliseconds(ms);
    while (true)
    {
        lock (log)
        {
            if (log.ToString().Contains(text))
            {
                return true;
            }
        }

        if (DateTime.UtcNow >= until)
        {
            return false;
        }

        await Task.Delay(100);
    }
}

async Task StopServer()
{
    if (server is null || server.HasExited)
    {
        return;
    }

    server.Kill(entireProcessTree: true);      // only the process this rig started
    await server.WaitForExitAsync();
    server = null;
}

// The server's process for this run: the environment "Rig" (no appsettings.Development.json,
// no user-secrets) and this run's settings as environment variables over appsettings.json.
ProcessStartInfo ServerStart(string extra)
{
    ProcessStartInfo psi = new ProcessStartInfo("dotnet", $"\"{dll}\" {extra}")
    { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = run };
    psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Rig";
    psi.Environment["DOTNET_ENVIRONMENT"] = "Rig";
    foreach ((string k, string v) in config)
    {
        psi.Environment[k] = v;
    }

    return psi;
}

// One key of the server's development user-secrets (tools\secrets.ps1) - read, never printed.
static string? DevelopmentSecret(string key)
{
    string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "UserSecrets", "owlos-server", "secrets.json");
    if (!File.Exists(file))
    {
        return null;
    }

    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
    return doc.RootElement.TryGetProperty(key, out JsonElement v) ? v.GetString() : null;
}

static string Now(byte[] secret) => Totp.Code(secret, Totp.StepOf(DateTimeOffset.UtcNow));

static (string Password, string Secret) Credentials(string text) =>
    (Regex.Match(text, @"Password \(shown once\): (\S+)").Groups[1].Value, Regex.Match(text, @"TOTP secret \(shown once\): (\S+)").Groups[1].Value);

static string LastLink(string dir, string to, string what)
{
    if (!Directory.Exists(dir))
    {
        return "";
    }

    foreach (string f in Directory.GetFiles(dir, "*.txt").OrderByDescending(f => f, StringComparer.Ordinal))
    {
        string text = File.ReadAllText(f);
        if (!text.StartsWith($"To: {to}\r\n"))
        {
            continue;
        }

        Match m = Regex.Match(text, $"#{what}=([A-Za-z0-9_-]+)");
        if (m.Success)
        {
            return m.Groups[1].Value;
        }
    }

    return "";
}

static async Task<string> Code(HttpResponseMessage r)
{
    try
    {
        string b = await r.Content.ReadAsStringAsync();
        using JsonDocument d = JsonDocument.Parse(b);
        return d.RootElement.TryGetProperty("error", out JsonElement e) ? e.GetString() ?? "" : "";
    }
    catch (JsonException)
    {
        return "";
    }
}

static async Task<JsonElement?> Body(HttpResponseMessage r)
{
    try
    {
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }
    catch (JsonException)
    {
        return null;
    }
}

static int FreePort()
{
    TcpListener l = new TcpListener(IPAddress.Loopback, 0);
    l.Start();
    int p = ((IPEndPoint)l.LocalEndpoint).Port;
    l.Stop();
    return p;
}

static int FreeUdpPort()
{
    using UdpClient u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
    return ((IPEndPoint)u.Client.LocalEndPoint!).Port;
}

// The data of the next event of this kind on a server-sent-events stream; "" when none came in time.
static async Task<string> NextEvent(StreamReader reader, string kind, CancellationToken stop)
{
    string? name = null;
    try
    {
        while (!stop.IsCancellationRequested)
        {
            string? line = await reader.ReadLineAsync(stop);
            if (line is null)
            {
                return "";
            }

            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                name = line["event: ".Length..];
            }
            else if (line.StartsWith("data: ", StringComparison.Ordinal) && name == kind)
            {
                return line["data: ".Length..];
            }
            else if (line.Length == 0)
            {
                name = null;
            }
        }
    }
    catch (OperationCanceledException)
    {
        // the time is up
    }

    return "";
}

// tests\ServerRig\Program.cs -> the server's folder two folders up.
static string ServerRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
    Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

// The PC board (firmware\pc\build\owlpc.exe). Its setup line goes on its input: never on its command line
// (a process list shows that) nor in a file. It runs while that input is open; what it says is kept line by line.
static (Process Board, List<string> Said) StartPcBoard(string folder, string outDir, SetupLine line, string loss, string screen = "", string[]? more = null)
{
    ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(folder, "build", "owlpc.exe"))
    {
        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = outDir,
    };
    foreach (string a in new[] { "--line-file", "-", "--seconds", "180", "--out", outDir })
    {
        psi.ArgumentList.Add(a);
    }

    if (loss.Length > 0)
    {
        psi.ArgumentList.Add("--loss");
        psi.ArgumentList.Add(loss);
    }

    if (screen.Length > 0)
    {
        psi.ArgumentList.Add("--screen");
        psi.ArgumentList.Add(screen);
    }

    foreach (string a in more ?? [])
    {
        psi.ArgumentList.Add(a);
    }

    Process board = Process.Start(psi)!;
    List<string> said = new List<string>();
    DataReceivedEventHandler keep = (_, e) =>
    {
        if (e.Data is not null)
        {
            lock (said)
            {
                said.Add(e.Data);
            }
        }
    };
    board.OutputDataReceived += keep;
    board.ErrorDataReceived += keep;
    board.BeginOutputReadLine();
    board.BeginErrorReadLine();
    board.StandardInput.WriteLine(line.Format());
    board.StandardInput.Flush();
    return (board, said);
}

// Closes the PC board's input, so it says goodbye and stops; its last line, the summary of what it counted.
static async Task<string?> StopPcBoard(Process board, List<string> said)
{
    board.StandardInput.Close();
    using CancellationTokenSource limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    try
    {
        await board.WaitForExitAsync(limit.Token);
    }
    catch (OperationCanceledException)
    {
        board.Kill();                          // only the process this rig started
    }

    board.WaitForExit();                       // what it said is all read
    board.Dispose();
    return await Said(said, "summary ", TimeSpan.Zero);
}

// The newest line the PC board said that starts so, waited for as long as the limit; null when none came.
static async Task<string?> Said(List<string> said, string start, TimeSpan limit)
{
    DateTime end = DateTime.UtcNow + limit;
    while (true)
    {
        lock (said)
        {
            string? line = said.LastOrDefault(s => s.StartsWith(start, StringComparison.Ordinal));
            if (line is not null)
            {
                return line;
            }
        }

        if (DateTime.UtcNow >= end)
        {
            return null;
        }

        await Task.Delay(100);
    }
}

// The PC board's last lines, for a check's note: it never says its secret.
static string SaidSoFar(List<string> said)
{
    lock (said)
    {
        return string.Join(" | ", said.TakeLast(12));
    }
}

// One count of the PC board's summary line ("summary stage=session welcomes=1 ..."), -1 when it is not there.
static int Counted(string? summary, string name)
{
    Match m = Regex.Match(summary ?? "", $@"\b{name}=(\d+)");
    return m.Success ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : -1;
}

static string LastLines(string text, int count) =>
    string.Join(" | ", text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(count));

// A display's picture two ways: the server's PNG (what the panel shows) and the PC board's BMP (what owl_frame
// made of the frames: 24 bits, rows from the bottom). Both widen 5-6-5 alike (Rgb565.Rgb), so they match exactly.
static (bool Same, string Note) SamePicture(byte[] png, string bmpPath)
{
    if (!File.Exists(bmpPath))
    {
        return (false, "the board wrote no BMP");
    }

    byte[] bmp = File.ReadAllBytes(bmpPath);
    (int Width, int Height, byte[] Rgb)? picture = ScreenPng.Read(png);
    if (picture is null || bmp.Length < 54)
    {
        return (false, $"PNG {png.Length} B, BMP {bmp.Length} B");
    }

    int width = BitConverter.ToInt32(bmp, 18);
    int height = BitConverter.ToInt32(bmp, 22);
    int row = (width * 3 + 3) & ~3;
    if (width != picture.Value.Width || height != picture.Value.Height || bmp.Length < 54 + row * height)
    {
        return (false, $"BMP {width} x {height}, PNG {picture.Value.Width} x {picture.Value.Height}");
    }

    byte[] rgb = picture.Value.Rgb;
    int differ = 0;
    for (int y = 0; y < height; y++)
    {
        for (int x = 0; x < width; x++)
        {
            int at = 54 + (height - 1 - y) * row + x * 3;
            int p = (y * width + x) * 3;
            if (bmp[at] != rgb[p + 2] || bmp[at + 1] != rgb[p + 1] || bmp[at + 2] != rgb[p])
            {
                differ++;
            }
        }
    }

    return (differ == 0, $"{width} x {height}, {differ} pixels differ");
}
