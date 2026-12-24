using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Owlos.Application;
using Owlos.FakeBoard;
using Owlos.Infrastructure;
using Owlos.Infrastructure.Data;
using Owlos.PanelDemo;
using Owlos.Protocol;
using Owlos.Render;
using Owlos.Server.Startup;

// PanelDemo [--port 8847]
//
// The panel with a house in it (README.md 9), to look at its pages: the whole
// server in this process on localhost (the pages from server\web, the
// controllers' UDP on the same port number), its own database owlos_panel -
// dropped and made anew at every start, never the site's own owlos - a person,
// and the controllers of DemoHouse as fake boards whose numbers move. The week
// before the start is made up (DemoHistory), so the strip and the graphs have a
// past; the Home dashboard is laid out, and the hall's displays show it and the
// clock; the bedroom's board gets a firmware built with its screen, and draws it itself.
// Build on a controller's page builds a real firmware with this computer's ESP-IDF;
// the boards were given this server's signer, so Send it over the air sends it to
// one (docs/PROTOCOL.md 12), which restarts into it and comes back with it.
// Ctrl+C, or stopping the preview, ends it all: the server lives in this
// process.

int port = 8847;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--port" && i + 1 < args.Length)
    {
        port = int.Parse(args[++i], CultureInfo.InvariantCulture);
    }
}

string root = ServerRoot();
string site = $"http://localhost:{port}";
const string Email = "demo@owlos.test";

// -- the demo's own database ---------------------------------------------------
string? from = Environment.GetEnvironmentVariable("OWLOS_DB");
if (string.IsNullOrEmpty(from))
{
    from = DevelopmentSecret("Db:Connection");
}

if (string.IsNullOrEmpty(from))
{
    Console.WriteLine("no database: no OWLOS_DB and no Db:Connection in the development user-secrets (DB.BAT start makes them)");
    return 2;
}

// Whatever the given connection names, the demo's database is owlos_panel: written here, never taken from outside.
string connection = new NpgsqlConnectionStringBuilder(from) { Database = "owlos_panel" }.ConnectionString;
string maintenance = new NpgsqlConnectionStringBuilder(from) { Database = "postgres" }.ConnectionString;
string? why = await DatabaseProbe.Problem(maintenance);
if (why is not null)
{
    Console.WriteLine($"no database reachable ({why}): DB.BAT start");
    return 2;
}

await using (NpgsqlConnection c = new NpgsqlConnection(maintenance))
{
    await c.OpenAsync();
    await using NpgsqlCommand drop = new NpgsqlCommand("DROP DATABASE IF EXISTS owlos_panel WITH (FORCE)", c);
    await drop.ExecuteNonQueryAsync();
    // The server makes its tables (the migrations) but not the database itself.
    await using NpgsqlCommand make = new NpgsqlCommand("CREATE DATABASE owlos_panel", c);
    await make.ExecuteNonQueryAsync();
}

// The server's files (its mails) in the demo's own folder, made anew too.
string run = Path.Combine(root, "data", "panel");
if (Directory.Exists(run))
{
    Directory.Delete(run, true);
}

Directory.CreateDirectory(run);

// -- the server, in this process -------------------------------------------------
Dictionary<string, string?> settings = new Dictionary<string, string?>
{
    ["Urls"] = site,
    ["Db:Connection"] = connection,
    ["Data:Dir"] = run,
    ["Mail:Mode"] = "log",
    ["Site:Url"] = site,
    ["Site:Web"] = Path.Combine(root, "web"),
    ["Admin:Key"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant(),
    ["Admin:Allow:0"] = "127.0.0.1",
    ["Admin:Allow:1"] = "::1",
    ["Accounts:Iterations"] = "100000",
    // A pepper of this run only: the database is new at every start.
    ["Accounts:Pepper"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
    // A reading every 10 s goes into the history (60 s on a site): the sparklines grow while one looks.
    ["Things:ReadingEverySeconds"] = "10",
    ["Boards:Port"] = port.ToString(CultureInfo.InvariantCulture),
    ["Boards:Bind"] = "127.0.0.1",
    ["Boards:PublicHost"] = "127.0.0.1",
    ["Boards:PingSeconds"] = "10",
    // The firmware's Build (docs/ARCHITECTURE.md 11.4) builds from the repository's own sources with this
    // computer's ESP-IDF, in a folder of the demo's own that stays between its starts: the chips' build
    // folders are kept, and a build made before comes at once.
    ["Firmware:Sources"] = Path.GetFullPath(Path.Combine(root, "..", "firmware")),
    ["Firmware:Work"] = Path.Combine(root, "data", "firmware-demo"),
};

WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    EnvironmentName = "Demo",
    ContentRootPath = AppContext.BaseDirectory,
});
builder.Configuration.AddInMemoryCollection(settings);
builder.WebHost.UseUrls(site);
builder.Services.AddOwlosInfrastructure(builder.Configuration);
builder.Services.AddOwlosApplication(builder.Configuration);
builder.Services.AddOwlosRender();
builder.Services.AddOwlosServer(builder.Configuration);
await using WebApplication app = builder.Build();
app.UseOwlosPipeline();
app.MapOwlos();
await app.StartAsync();

// Ctrl+C stops the server (its own console lifetime); the boards and the numbers stop with it.
using CancellationTokenSource stop = new CancellationTokenSource();
app.Lifetime.ApplicationStopping.Register(() => stop.Cancel());

// -- the person -------------------------------------------------------------------
string password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(15)).Replace('+', 'x').Replace('/', 'y');
using HttpClient http = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() }) { BaseAddress = new Uri(site) };
// The server takes a change only from its own pages (Shield.Csrf): this client says it is one.
http.DefaultRequestHeaders.Add("Origin", site);
await Must(http.PostAsJsonAsync("/api/auth/register", new { email = Email, password, name = "Demo" }), "register");
string token = LastLink(Path.Combine(run, "mail"), Email, "verify");
await Must(http.PostAsJsonAsync("/api/auth/verify", new { token }), "verify the e-mail");
await Must(http.PostAsJsonAsync("/api/auth/login", new { email = Email, password }), "sign in");
await File.WriteAllTextAsync(Path.Combine(run, "demo.txt"), $"The panel demo's person (a new one at every start)\r\ne-mail: {Email}\r\npassword: {password}\r\n");

// -- the house: each controller added and wired, as a person does it in the panel ----
JsonSerializerOptions web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
List<DemoThing> things = new List<DemoThing>();
// whose firmware the boards take over the air: this server's, as a board set up over USB from the panel is given it
string signer = "";
foreach (DemoController c in DemoHouse.Controllers)
{
    HttpResponseMessage added = await Must(http.PostAsJsonAsync("/api/things", new { name = c.Name, chip = c.Chip }), "add " + c.Name);
    using JsonDocument doc = JsonDocument.Parse(await added.Content.ReadAsStringAsync());
    Guid id = doc.RootElement.GetProperty("thing").GetProperty("id").GetGuid();
    string line = doc.RootElement.GetProperty("setupLine").GetString() ?? "";
    signer = doc.RootElement.GetProperty("signer").GetString() ?? "";
    if (c.Devices.Count > 0)
    {
        await Must(http.PutAsJsonAsync($"/api/things/{id}/wiring", new WiringRequest(c.Chip, c.Devices), web), "wire " + c.Name);
    }

    things.Add(new DemoThing(c, id, line));
}

// -- the boards ---------------------------------------------------------------------
Catalog catalog = CatalogFiles.Beside();
DateTimeOffset start = DateTimeOffset.UtcNow;
Dictionary<string, BoardClient> boards = new Dictionary<string, BoardClient>();
List<Task> runs = new List<Task>();
async Task<BoardClient> StartBoard(DemoThing t)
{
    SetupLine line = SetupLine.Parse(t.SetupLine) ?? throw new InvalidOperationException($"not a setup line for {t.C.Name}");
    BoardSetup setup = new BoardSetup(t.C.Chip, "0.1.0", t.C.Board, new byte[] { 0x02, 0x0F, 0xA4, 0x00, 0x00, t.C.Last }, 1400);
    BoardClient board = t.C.Via is null
        ? new BoardClient(line, setup, await UdpWay.To(line.Host, line.Port), seed: t.C.Last)
        : boards[t.C.Via].Child(line, setup);
    board.Signer = Base64Url.DecodeFromChars(signer);
    board.Rssi = (sbyte)t.C.Rssi;
    board.Ip = new byte[] { 192, 168, 1, t.C.Last };
    DemoController controller = t.C;
    board.ValuesOf = devices => DemoValues.Of(controller, devices, catalog, DateTimeOffset.UtcNow);
    board.Said += s => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {controller.Name}: {s}");
    boards[t.C.Key] = board;
    runs.Add(board.Run(stop.Token));
    return board;
}

foreach (DemoThing t in things.Where(t => t.C.Story != DemoStory.Never))
{
    await StartBoard(t);
}

foreach ((string key, BoardClient board) in boards)
{
    if (!await board.Until(b => b.WiringsTaken > 0 && b.Reports > 0, TimeSpan.FromSeconds(40)))
    {
        Console.WriteLine($"{key}: did not take its wiring in 40 s - the panel shows it as it is");
    }
}

// -- the made-up past -----------------------------------------------------------------
int written;
using (IServiceScope scope = app.Services.CreateScope())
{
    written = await DemoHistory.Write(scope.ServiceProvider.GetRequiredService<OwlosDb>(), catalog, things, start);
}

// -- the dashboards, as a person lays them out ---------------------------------------
Guid home = await DemoDashboard.Make(http, web, things);
Guid air = await DemoDashboard.MakeAir(http, web, things);

// -- the displays: the hall's panel shows Home, its door and the living room's shelf the clock, the bedroom's board its
// air, at the house's time --
string houseZone = ScreenZones.Find(TimeZoneInfo.Local.Id) is null ? "UTC" : TimeZoneInfo.Local.Id;
Guid ThingOf(string key) => things.First(t => t.C.Key == key).Id;
await Must(http.PutAsJsonAsync($"/api/things/{ThingOf("hall")}/screens/panel", new { dashboardId = home, timeZone = houseZone }, web), "show Home in the hall");
await Must(http.PutAsJsonAsync($"/api/things/{ThingOf("hall")}/screens/round", new { dashboardId = (Guid?)null, timeZone = houseZone }, web), "the door's clock");
await Must(http.PutAsJsonAsync($"/api/things/{ThingOf("living")}/screens/shelf", new { dashboardId = (Guid?)null, timeZone = houseZone }, web), "the shelf's clock");
await Must(http.PutAsJsonAsync($"/api/things/{ThingOf("bedroom")}/screens/screen", new { dashboardId = air, timeZone = houseZone }, web), "show Bedroom air on its board");

// -- the bedroom's board gets a firmware built with that screen (docs/ARCHITECTURE.md 11.4): it starts again and draws
// the screen itself, and the server sends it only the screen's settings --
DemoThing selfDrawn = things.First(t => t.C.Key == DemoHouse.BuiltWithItsScreen);
HttpResponseMessage blob = await Must(http.GetAsync($"/api/things/{selfDrawn.Id}/screens/screen/built.bin"), "the bedroom's screen as a build holds it");
BoardClient selfDrawing = boards[selfDrawn.C.Key];
int welcomed = selfDrawing.Welcomes;
selfDrawing.Flashed(new[] { BoardScreen.FromBlob(await blob.Content.ReadAsByteArrayAsync()) });
if (!await selfDrawing.Until(b => b.Welcomes > welcomed, TimeSpan.FromSeconds(40)))
{
    Console.WriteLine($"{selfDrawn.C.Key}: not welcomed again in 40 s after its new firmware - the panel shows it as it is");
}

Console.WriteLine();
Console.WriteLine($"OWLOS panel demo: {site}");
Console.WriteLine($"  sign in as {Email}; the password is in {Path.Combine(run, "demo.txt")} (a new one at every start)");
Console.WriteLine($"  {things.Count} controllers, {written} made-up readings of the day before; the garage says goodbye in a minute");
Console.WriteLine("  Ctrl+C ends the demo.");
Console.WriteLine();

// -- the numbers move ------------------------------------------------------------------
DateTimeOffset garageLeaves = DateTimeOffset.UtcNow.AddSeconds(60);
bool garageLeft = false;
try
{
    while (!stop.IsCancellationRequested)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), stop.Token);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (DemoThing t in things.Where(t => boards.ContainsKey(t.C.Key)))
        {
            BoardClient board = boards[t.C.Key];
            foreach (DeclaredValue v in board.Declared().Where(v => !v.Writable && v.Kind != ValueKind.Text))
            {
                double? value = DemoValues.At(t.C, v.Device, v.Name, now);
                if (value is not null)
                {
                    try
                    {
                        board.Set(v.Device, v.Name, DemoValues.Wire(v.Kind, value.Value));
                    }
                    catch (ArgumentException)
                    {
                        // A wiring kept a moment ago replaced the values: the next round sets the new ones.
                    }
                }
            }
        }

        if (!garageLeft && now >= garageLeaves && boards.TryGetValue("garage", out BoardClient? garage))
        {
            garage.Leave();
            garageLeft = true;
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} Garage: said goodbye (its light went off)");
        }
    }
}
catch (OperationCanceledException)
{
    // Ctrl+C
}

await Task.WhenAll(runs.Select(r => r.ContinueWith(_ => { }, TaskScheduler.Default)));
await app.StopAsync();
return 0;

// A call that must work for the demo to go on; otherwise the demo stops, saying which and the status.
static async Task<HttpResponseMessage> Must(Task<HttpResponseMessage> call, string what)
{
    HttpResponseMessage r = await call;
    if (!r.IsSuccessStatusCode)
    {
        throw new InvalidOperationException($"the demo could not {what}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    }

    return r;
}

// The newest mail's link token of that kind (#verify=, #reset=) to that address, from the log mailer's folder.
static string LastLink(string dir, string to, string what)
{
    foreach (string f in Directory.GetFiles(dir, "*.txt").OrderByDescending(f => f, StringComparer.Ordinal))
    {
        string text = File.ReadAllText(f);
        Match m = Regex.Match(text, $"#{what}=([A-Za-z0-9_-]+)");
        if (text.StartsWith($"To: {to}\r\n", StringComparison.Ordinal) && m.Success)
        {
            return m.Groups[1].Value;
        }
    }

    throw new InvalidOperationException($"no {what} mail to {to} in {dir}");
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

// The server's folder: two folders above this source file, as the compiler wrote its path in.
static string ServerRoot([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
