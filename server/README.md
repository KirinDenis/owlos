# The OWLOS server

The server OWLOS controllers talk to, and the panel of the people who own
them. A person registers, adds a controller and gets its setup line; the
controller (ESP32 family, ESP-IDF, one firmware for all of them) talks to the
server over UDP (../docs/PROTOCOL.md): it says what it has and reports its
values, and is sent what the person sets, the wiring set in the panel and the
pictures for its displays. The history of every number is kept for graphs.
The panel (`web/`), in place of the old Windows (WPF) admin, is a site:
controllers, their values and graphs, dashboards, displays.

Its base is the NOSTALGIA server - accounts, protection, the admin API, the
same code style - moved onto Entity Framework Core and given things.
ASP.NET Core 9, PostgreSQL 17 (chosen with vectors in mind: pgvector, later).

```
DB.BAT start                          the development database, once (section 8)
RUN.BAT [port]                        the server on http://localhost:8845, its UDP on the same number
dotnet test tests\Owlos.Tests         the unit tests
dotnet run --project tests\ServerRig  the whole server against PostgreSQL
dotnet run --project tests\PanelDemo  the panel with a made-up house in it (section 9)
```

## 1. Layers (clean architecture)

Dependencies point inward only.

```
server/
  Owlos.Domain/          entities and rules, no dependencies at all
  Owlos.Protocol/        the controllers' protocol (../docs/PROTOCOL.md): packets,
                         sealing, messages - the server's and the fake board's
  Owlos.Application/     use cases + ports (interfaces); no ASP.NET, no SQL
  Owlos.Render/          the displays' pictures, drawn by native/'s owlscreen and
                         packed as frames (../docs/ARCHITECTURE.md 8)
  Owlos.Infrastructure/  PostgreSQL (EF Core + Npgsql), migrations, SMTP / log
                         mailer, password hashing, TOTP, clock
  Owlos.Server/          HTTP: endpoints, middleware, authentication; the
                         controllers' UDP gateway; the composition root
  native/                owlscreen: the firmware's own screen drawing (owl_gfx,
                         owl_screen) as a library for Owlos.Render, which builds it
  web/                   the panel's pages (development: Site:Web)
  web/lib/esptool/       esptool-js (Espressif, Apache 2.0): the panel writes firmware with it
  web/firmware/          each chip's firmware for the panel, from ../firmware/BUILD.BAT (not in git)
  tools/                 FirmwareCatalog (catalog/ into the firmware's C), FirmwarePack (a
                         firmware build into web/firmware), secrets.ps1, db.ps1
  tests/Owlos.Tests/     unit tests of everything, fakes in memory for the ports
  tests/ServerRig/       the whole server against a real PostgreSQL
  tests/FakeBoard/       a controller in C#, speaking the protocol over UDP
  tests/PanelDemo/       the panel with a made-up house in it (section 9)
```

- **Domain**: User, Identity, Session, OneTimeToken, Ban, ActivityEvent;
  Thing (with its wiring and its key), ThingProperty, Reading, ThingLink (a
  stretch online); Dashboard and its tiles; Screen (what a display shows).
  The rules live here: the shape of an e-mail, the password policy, a
  property's id and the one spelling of its value, a tile's kinds.
- **Application**: one class a use case; each takes a request and returns a
  `Result` - an expected outcome (a wrong password, an old link, a value of
  the wrong type) is a result, never an exception. Ports: IUsers, ISessions,
  ITokens, IBans, IActivity, IAdminSecrets, ILoginLocks, IThings, IReadings,
  ILinks, IBoardKeys, IDashboards, IScreens, IStoreHealth, IMailer,
  IPasswordHasher, ITotp, IClock, IRandom, IScreenPainter (Owlos.Render's).
- **Infrastructure**: the ports over PostgreSQL with EF Core (section 7).
- **Server**: minimal APIs, one file of endpoints per area, each route a
  named handler (`auth.MapPost("/login", Login)`), bodies bound with
  `[FromBody]`; middleware for protection; the standard ASP.NET
  authentication and authorization.
- **The textbook ASP.NET Core way**: every service is in the DI container
  and takes what it needs itself - `IOptions<T>` for its settings,
  `ILogger<T>` for its log. Each layer registers its own:
  `AddOwlosInfrastructure`, `AddOwlosApplication`, `AddOwlosServer`.
  Start-up work is hosted services, one a file: DatabaseStartup (the database
  answers, then the migrations), GuardStartup (the IP guard's blocks),
  Maintenance (hourly clean-up), MailOutbox (the mail queue), UdpGateway (the
  controllers' sessions), ScreenWorker (the displays' pictures). Program.cs
  is only the table of contents.
- **Who calls whom**: Server -> use cases -> Domain; the use cases reach
  storage, mail and the clock only through their ports; Infrastructure
  implements the ports and calls nothing. No endpoint calls a store itself.
- **Code style**, kept by the build (`.editorconfig`, warnings are errors):
  braces always, no `var`, plain code over clever, one class a file in the
  server.
- **Settings**: `Owlos.Server/appsettings.json` documents every key with its
  default; `appsettings.<Environment>.json` over it (Development: RUN.BAT);
  then user-secrets (Development only, outside the repository), environment
  variables (`Section__Key`: a server's secrets) and the command line. Each
  section is an options class bound with unknown keys refused, checked by its
  attributes and its IValidateOptions on start: a typo, a wrong type, a value
  out of range, no `Site:Url` / `Db:Connection` / `Accounts:Pepper`, an admin
  key under 16 characters - each stops the start, all listed at once. A
  database that does not answer stops it too: there is no server without a
  database and no store in memory (the memory ports are the tests' fakes).
- **Strict JSON**: a body with a field the call does not take, a value of the
  wrong kind, or no JSON at all is refused - 400 `bad_request` - before any
  use case runs (`UnmappedMemberHandling.Disallow`,
  `RouteHandlerOptions.ThrowOnBadRequest`, Shield.BadRequests).

## 2. Accounts

**No e-mail address is kept.** The database holds only
`email_key = HMAC-SHA256(pepper, lower(trim(email)))`; the pepper is a secret
outside the database (`Accounts:Pepper`, 32 random bytes; it must be backed
up apart from the database - lose it and no e-mail finds its account). An
address lives only in memory, for the one request that needs it:
registration (the verification mail), "forgot my password" (typed again),
changing it (old and new typed). So the server never writes to a person on
its own, the admin never sees an address (to find someone the admin types
it, the server hashes it), and a leaked database shows none.

- **Register**: e-mail + password + display name. A password of at least 10
  characters, not the e-mail, not one of the commonest. The answer never says
  whether the e-mail has an account: "check your mail". An address gets 5
  mails a day from the server at most, whatever asks for them (register,
  recover, change e-mail), so nobody makes the server a stranger's mail
  cannon; and the verification mail carries no name typed - nothing a
  stranger wrote reaches an address that has not said yes.
- **Verify e-mail**: a one-time link (32 random bytes, stored hashed, 24 h).
  Until verified a person can sign in and look around, not enrol a thing.
  An account never verified goes after `Accounts:UnverifiedDays` (7): the
  hourly clean-up wipes it as a deletion does, 200 a run at most.
- **Sign in**: e-mail + password -> the cookie `owl_session` (32 random
  bytes, stored hashed, HttpOnly, Secure behind https, SameSite=Lax, 30 days,
  sliding). 5 wrong passwords for an account in 15 minutes from one network
  (an IPv4 address, an IPv6 /64) lock it for 15 minutes there, so a
  stranger's guesses lock the stranger out, not the person; 50 from
  everywhere lock it for everyone (a guess spread over many networks). The
  admin page's sign-in counts apart: wrong passwords on the public one never
  lock an admin out of it. Kept in the database (`login_locks`), so a
  restart forgives nobody.
- **Recover**: the same answer whatever the e-mail; a one-time link for 30
  minutes; using it ends every session of the account.
- **Change password, change e-mail** (verified again), **sign out**, **sign
  out everywhere**, **my sessions** (device, last used, end one).
- **My data**: an export as JSON (the account, its sessions and activity, its
  dashboards, the firmware built for it and sent over the air); delete my
  account (the state deleted, the personal data wiped, the activity
  anonymised; the things with their readings, the dashboards, the firmware
  builds with their logs, and their firmware and screens unless another
  person's build has the same, and the updates over the air deleted).
- **Passwords**: PBKDF2-SHA256, 600 000 iterations, a 16-byte salt, stored
  with their parameters so they can be raised later. Half the processor's
  cores hash at once at most and the rest wait their turn, so a flood of
  sign-ins never takes every core from the server.
- **Another way in later** (Google): an `identities` table (provider,
  subject); nothing in the user table depends on how a person signs in.
- **Mail**: `Mail:Mode=log` writes each mail to `data\mail`; `smtp` sends
  from a background outbox, so the request that sends a mail answers at once.

## 3. Protection

What an application can do is done here; a flood that fills the line is the
network's job (a proxy in front, the provider's filters).

- **Rate limits** per client network (an IPv4 address, an IPv6 /64: one
  machine has a whole /64 to hop through): every request (a board's reports too),
  stricter for `/api/auth/*`, `/api/me*`, `/api/things*`, `/admin/api/*`,
  strictest for sign-in, register, verify, recover, reset and delete.
- **The IP guard**: every bad sign is points against a network (as the rate
  limits count them) - a wrong password, a rate-limit hit, a malformed
  request, a request too big, a scanner's path or tool, a 404 flood, another
  site's Origin. 20 points in 10 minutes block the network for 15 minutes,
  then 1 hour, then 24 hours, kept in the database; a block that ended is
  forgotten after `Guard:MemoryDays` (30). An allow-list is never blocked,
  and the machine itself (127.0.0.0/8, ::1) is always on it; the admin cannot
  block the network they come from. The block lands in memory at once; its
  row is written after the request, unwaited for.
- **Never punished**: a 404 the site's own page asked for, the files browsers
  ask for by themselves (`/favicon.ico`, `/robots.txt`, ...), and **everything
  a board does** - a stale token, a malformed report, a body too big on
  `/api/thing/*`. An old board reporting every 10 s with a replaced token
  must not block its owner's home; its token is 32 random bytes, so guessing
  is no attack.
- **The guard's journal**: the last 500 signs in memory (when, address, sign,
  method and path without the query, User-Agent); the admin sees them.
- **Scanners**: a scanner's path (`/.env`, `/.git/`, `/wp-login.php`, any
  `.php`, ...) weighs 7 points, so three block; a scanner's User-Agent 5. Both
  answer a plain 404. Matched by whole path segments; a unit test walks every
  file under `web/` and proves none of ours is a probe.
- **Bodies**: Kestrel's limit is 64 KB. A body announced over it is refused
  with 413 `too_big` before anything reads it.
- **Headers**: a Content-Security-Policy of this site only (`default-src
  'self'`, no eval - only this site's WebAssembly may be compiled, the
  screens' twin - and `frame-ancestors 'none'`), nosniff, Referrer-Policy,
  Permissions-Policy (the serial port for the site's own pages - the panel
  sets a board up over USB - and no camera, USB, HID, Bluetooth, place or
  payment), no-store, HSTS behind https.
- **CSRF**: SameSite=Lax cookies + an Origin check on every state-changing
  request that carries an Origin (a board sends none).
- **Client address**: from the connection, or from X-Forwarded-For only when
  the request comes from a proxy: the machine itself (127.0.0.0/8, ::1)
  always, so a proxy on the same machine needs no setting, and the ones in
  `Net:Proxies`. A request from a private address that is not one and sends
  X-Forwarded-For is said once in the log: a proxy in front that the list
  lacks, whose clients all look like one.
- **Secrets** are never in a file of the repository: user-secrets in
  development, environment variables on a server.
- **Privacy**: activity keeps an address for `Privacy:KeepDays` (30), then
  erases it, and is itself kept `Privacy:KeepActivityDays` (365); last_seen
  is written at most once a minute.
- **Firmware over the air**: a controller takes one only when this server's
  firmware key signed it (section 6, ../docs/PROTOCOL.md 12). The key is made
  from the pepper and lives in memory only; no build sees it. A board learns
  whose key it takes over the USB cable only, so a setup line given out opens a
  session but sends no firmware, and a copy of the database signs none.

## 4. The admin API - protected three times

1. **Its own path and key**: `/admin/api/*` wants `Authorization: Bearer <admin
   key>` (`Admin:Key`); without it the path answers 404, as if it were not there.
2. **Only from allowed addresses**: `Admin:Allow` (addresses or CIDR); else 404.
3. **An admin with a second factor**: e-mail, password and a TOTP code; the
   session in the `X-Admin-Session` header, 30 minutes idle, 8 hours at most;
   every action written to the activity. The TOTP secrets are sealed in the
   database (AES-256-GCM, a key derived from the pepper, bound to the admin's
   id). `Admin:RequireTotp=false` drops the code on a developer's machine only,
   and the server warns at start.

`dotnet Owlos.Server.dll admin create <email>` makes the first admin and
prints its password and TOTP secret once, to that console only.

What it offers: users (list and search - a whole typed address, a name, a
state - never an address shown), a user's card (sessions, activity), block
and unblock (a blocked person's boards are refused too: those online are
told ERROR 3 and their sessions end at once), end sessions, mark
verified, delete; statistics (users, things online, properties, registrations
and sign-ins per day); protection (blocks, lift, block by hand, the guard's
counters and journal); admins (make, remove, with TOTP); who is in the admin
(live admin sessions, the last sign-ins, made and refused).

## 5. The API for people

```
POST   /api/auth/register      {email, password, name}   -> 202 "check your mail"
POST   /api/auth/verify        {token}                   -> 200
POST   /api/auth/login         {email, password}         -> 200 + cookie
POST   /api/auth/logout                                  -> 200
POST   /api/auth/logout-all                              -> 200
POST   /api/auth/recover       {email}                   -> 202
POST   /api/auth/reset         {token, password}         -> 200
GET    /api/me                                           -> {id, name, verified, role}
PATCH  /api/me                 {name}                    -> 200
POST   /api/me/password        {old, new}                -> 200
POST   /api/me/email           {old, email, password}    -> 202
GET    /api/me/sessions                                  -> [...]
DELETE /api/me/sessions/{id}                             -> 200
GET    /api/me/export                                    -> JSON
DELETE /api/me                 {password}                -> 200
GET    /health                                           -> 200 when the database answers
```

The links in the mails open `web/account.html#verify=<token>` and
`#reset=<token>`. Who asks is decided by the standard authentication
(Security/SessionAuth.cs): the scheme `owl` over the session cookie, `owl-admin`
over the admin session, `owl-thing` over a board's token (section 6), each
giving a ClaimsPrincipal, so `RequireAuthorization` and the policies `admin`
and `thing` work as anywhere in ASP.NET.

Every refusal is `{error: "code", message}` with a stable code (Domain/Errors.cs):
`bad_request`, `bad_password`, `locked`, `blocked`, `not_verified`,
`rate_limited`, `too_big`, `bad_thing_token`, `bad_property`, `bad_value`,
`read_only`, `too_many`, ...

## 6. Things

A thing is one controller. Its values come from its devices, as its wiring
names them: `dht1.temperature`, `relay1.on`, `sys.rssi`. The controller says
what it has; the server keeps the last value of each, the history of the
numbers, and the person's wishes.

**A person's calls** (signed in; adding a controller needs a verified e-mail):

```
GET    /api/things                                        -> [thing]
POST   /api/things             {name, chip}               -> 201 {thing, token, setupLine, signer}  (the token and the line: this once)
GET    /api/things/cards                                  -> [{thing, properties}]         (the list's cards; properties in the wiring's order)
GET    /api/things/strips?hours=24                        -> [{thing, online, spans}]      (when each was online)
GET    /api/things/{id}                                   -> {thing, properties}
PATCH  /api/things/{id}        {name}                     -> 200
DELETE /api/things/{id}                                   -> 200 (its properties, history, links and displays too)
POST   /api/things/{id}/token                             -> {thing, token, setupLine, signer}  (the old ones end at once)
PUT    /api/things/{id}/properties/{driver}/{name} {value} -> the property, its wish set
GET    /api/things/{id}/readings/{driver}/{name}?hours=24 -> [{at, value}]                (oldest first)
GET    /api/things/{id}/series?hours=24&points=48[&driver=&name=] -> [{driver, name, type, unit, points}]
GET    /api/things/{id}/wiring                            -> what is wired to it, what the board runs, its pins' notes
PUT    /api/things/{id}/wiring {chip, devices}            -> the wiring; 400 bad_wiring with each problem
GET    /api/things/{id}/links?days=7                      -> when it was online, how it dropped, restarts, where it was
GET    /api/catalog                                       -> the chips (every pin), the drivers and the boards, for the wiring
GET    /api/live                                          -> server-sent events: values, online, offline, wishes, wirings, displays, builds, updates
```

A person has 8 live streams at most. The panel's page holds one only while
it is seen: a page hidden for a minute lets it go and reads its data again
once it is seen (`web/js/live.js`), so pages put away hold no connection -
over plain http a browser has six for a server.

A thing: `{id, name, board, firmware, chip, created, lastSeen, online,
hasKey, devices, wiringOnBoard, lastReset, rssi, problems}`; online when
heard from within `Things:OnlineSeconds` (60), offline at once after its
goodbye. A property: `{driver, name, type, access, unit, value, reportedAt,
desired, desiredAt}`. A series step: the average, the lowest and the
highest of its readings. Another person's thing answers 404 `not_found` to
every call - "not yours" and "none" are one. One person has
`Things:MaxThingsPerPerson` (32) things at most.

**The wiring** is the person's: which driver sits on which pins, with which
options, chosen in the panel from the catalog (`../catalog`: the chips with
every pin, the drivers with their pins, options and values). It is kept only
when every device fits the chip - each problem is named at its device - and
the controller takes it by a transfer (../docs/PROTOCOL.md 6): one firmware,
whatever is wired. A board OWLOS knows (`catalog/boards.json`: the OWLOS Air
Quality, LCDWIKI's E32R35T) is a wiring written once: the panel sends its devices as the wiring
of a new controller, and the server checks every board at its start, so a
board that does not fit its chip stops the start as a broken catalog does.

**A controller over UDP**, the firmware's way (`Boards:*`): the setup line,
`owl1 <host> <port> <id> <secret>`, tells it where the server is and opens
its sealed session (AES-128-GCM). It says HELLO, declares its values,
reports them as they change and pings every `Boards:PingSeconds` (20); the
server sends it wishes, its wiring and its displays' pictures at once. A
controller behind another (over ESP-NOW) has its packets FORWARDed, sealed
with its own key; an Arduino on a controller's UART is part of that
controller's wiring (PROTOCOL.md 9). Each stretch online is kept as a link -
how it ended (a goodbye, a restart, silence), its signal, where it was - for
`Boards:KeepLinksDays` (365). What comes outside a session - a HELLO, a
packet of a session the server does not know - is answered within a budget
a network (`Boards:PacketsPerSecond` (200), `Boards:HellosPerMinute` (60));
a session's own packets open with its key and are never counted, so a flood
from a board's own address - its home's - does not cut the board off.

**A board over HTTP**, the first way, stays for a board that cannot speak UDP; the
secret of its setup line is its token:

```
POST /api/thing/report
Authorization: Bearer <the thing's token>
{"board": "esp32s3", "firmware": "owlos 2.0.0",
 "properties": [
   {"driver": "bme280", "name": "temperature", "type": "float", "access": "read",  "unit": "C", "value": "21.5"},
   {"driver": "led",    "name": "on",          "type": "bool",  "access": "write", "unit": "",  "value": "false"}]}

-> 200 {"desired": [{"driver": "led", "name": "on", "value": "true"}], "reportEverySeconds": 10}
```

- **Ids**: a driver's and a property's id is a short word of small letters,
  digits and `_`, starting with a letter (`^[a-z][a-z0-9_]{0,31}$`).
- **Types**: `text`, `int`, `float`, `bool`. **Access**: `read` (the board
  only reports it; the default) or `write` (a person may set it).
- **Values travel as text**, in one spelling the board's C and the browser
  read alike: numbers with a point and no thousands (`21.5`, `-7`), booleans
  `true` / `false` (`1`, `0` and any case are taken and kept as `true` /
  `false`); trimmed, 256 characters at most, no control characters. A unit
  16 characters at most; a board's and a firmware's name 40.
- **A report is all or nothing**: one bad property (a bad id, a value not of
  its type, a property named twice) refuses it - 400 `bad_property` or
  `bad_value` - and nothing of it is kept. A thing has `Things:MaxProperties`
  (128) properties at most, known and new together.
- **Wishes**: a person sets a writable property; the value is normalised to
  its type (400 `bad_value`), a read-only one is refused (409 `read_only`).
  Every report's answer carries every wish until the board reports that
  value; a wish not carried out in 10 minutes is dropped, and so is one whose
  property the board now reports read-only. The board need not remember
  anything: it sets what the answer says, and reports again.
- **The history**: the numbers (int, float, bool as 1 / 0; not text) go into
  `readings`, one a property every `Things:ReadingEverySeconds` (60) at most,
  however often the board reports, and `Things:ReadingsPerDay` (30 000) a
  thing at most: one of more numbers than a day holds at that pace keeps
  each less often - never none. Kept `Things:KeepReadingsDays` (90), then
  the hourly clean-up erases them, 10 000 at a time. A graph asks 1 to 2160 hours and gets the
  newest `Things:MaxReadings` (5000), oldest first.
- **The token**: 32 random bytes (base64url, 43 characters), shown once at
  enrolment or renewal; only its SHA-256 is kept. A board's refusals: 401
  `bad_thing_token` (none, wrong, replaced, the thing or its owner's account
  deleted), 403 `blocked` (its owner is blocked), 400, 413. None of them is
  ever a point of the IP guard (section 3).
- **Reports** come every `reportEverySeconds` of the last answer (10): the
  server can slow its boards down without a firmware change.

**Dashboards**: a person's own pages of tiles, of any of their controllers'
values (../docs/ARCHITECTURE.md 7):

```
GET    /api/dashboards                                    -> [dashboard]
POST   /api/dashboards         {name}                     -> 201 the dashboard, no tiles yet
GET    /api/dashboards/{id}                               -> {id, name, columns, rows, tiles, created, updated}
PUT    /api/dashboards/{id}    {name, columns, tiles}     -> the whole dashboard; 400 bad_dashboard with the first problem
DELETE /api/dashboards/{id}                               -> 200
```

A tile: `{kind, x, y, w, h, title, thing, driver, name, min, max, hours}` on
the dashboard's grid, none on another; the kinds `value`, `gauge` (a number
between min and max), `graph` (over hours), `switch` (a value the person
may set), `text` (its title) and `clock`. A tile of a value names one of
the person's own controllers'; the first problem is said with the tile's
number.

**Displays**: what the server draws for each display of the person's
controllers (../docs/ARCHITECTURE.md 8):

```
GET    /api/screens                                       -> [display]: what it shows, how it stands
GET    /api/screens/zones                                 -> [{id, offset, january, july}]: the time zones this server knows
PUT    /api/things/{id}/screens/{device} {dashboardId, timeZone} -> the display (dashboardId null: the clock)
GET    /api/things/{id}/screens/{device}/picture.png      -> the picture it is sent, as a PNG
GET    /api/things/{id}/screens/{device}/built.bin        -> the screen as a firmware holds it: its layout, then its settings
GET    /api/things/{id}/screens/{device}/twin             -> what the panel's twin draws it from: {wiring, screen, values, histories, properties, online, now}
POST   /api/things/{id}/screens/{device}/draft {name, columns, tiles} -> the twin's bytes for a screen not saved, with {layout, held, gone}
GET    /api/things/{id}/screens/build.h                   -> the C header of its displays' screens, for firmware/BUILD.BAT (OWL_BUILT)
```

**Firmware**: the server builds a controller's OWLOS firmware with its
displays' screens built in (../docs/ARCHITECTURE.md 11.4); the panel writes it
over USB, or the server sends it over the air:

```
POST   /api/things/{id}/builds                            -> a build: queued, or done at once when the same inputs were built before
GET    /api/things/{id}/builds                            -> {can, why, builds, signer, air, update}: whether this server builds, its 10 last builds, over the air
GET    /api/builds/{id}                                   -> how the build stands
GET    /api/builds/{id}/log                               -> what it says, as server-sent events: "log" (whole lines), then "end" (the build)
GET    /api/builds/{id}/{file}                            -> once it is done: manifest.json and the parts it names
POST   /api/builds/{id}/send                              -> an update: over the air to its controller, in the controller's session
```

A build: `{id, thing, chip, version, state, cached, size, error, commit,
dirty, ahead, created, started, finished}` - `state` one of `queued`,
`running`, `done`, `failed`; `version` what the firmware says it runs,
OWLOS's version and the first 12 signs of the build's key
(`0.1.0+3fa2c1d09e8b`); `ahead` the builds that go before a queued one;
`commit` the sources' commit, `""` when they are not in git, and `dirty`
whether what a build reads differs from it. The key is a SHA-256 of the
sources' files (../firmware: the top's build files, `main/`, `components/`),
the chip, ESP-IDF's version and the screens' header (`build.h`). The same key
is built once: asked again, it is `done` at once with `cached` true, and
costs nothing. The rest wait for the one builder, oldest first, and a build
the server stopped in the middle of waits again at the next start. A person
has one build on its way (409 `conflict`) and `Firmware:PerDay` in 24 hours
(429 `rate_limited`); `Firmware:Queue` builds wait at most, everyone's (429).
A controller with no chip, or with no display to build in, is 409
`conflict`; a server that builds no firmware answers 503 `no_builds`, with
why. A log's events carry the byte the next one starts at as their id, so
an EventSource opened again goes on from where it was; a person follows 4
logs at once at most. The files are only those of a finished build:
`manifest.json` and the `.bin` parts it names (404 else).

**Over the air** (../docs/PROTOCOL.md 12), a done build goes to its controller
in the controller's own session, signed by this server's firmware key: ECDSA
on P-256 made from the pepper (HKDF, `owlos firmware key v1`), so the pepper
is still the one secret to back up, and the same pepper gives the same key - a
controller given it once takes this server's firmware for good. Its signer, the
first 16 bytes of the SHA-256 of the public key as 22 characters of base64url,
is `signer` in the builds list and in a new controller's or a new key's answer;
the panel hands it to the board over USB with the setup line, or once it has
written a build. A board says it in every HELLO, and `air` is whether it is
this server's. A build goes only to my own controller (404 else) that is
online, of the build's chip, given this server's signer and running another
firmware, no newer OWLOS than the build's, with none on its way to it already -
409 `conflict` with why, else. Each is signed for its controller alone, and a
board takes no older OWLOS over the air (../docs/PROTOCOL.md 12).
An update: `{id, build, thing, version, from, state, size, sent, words,
created, started, finished}` - `state` one of `waiting` (for the controller's
session, 10 minutes at most), `sending`, `written` (the controller has it
whole, its signature held, and restarts into it), `running` (it came back with
it), `went_back` (it came back with the firmware it had: the new one did not
reach the server within 5 minutes, or restarted on the way, and the controller
went back to its other slot), `refused` (the controller would not take it) and
`failed` (3 tries did not get it through, it waited too long, or the build's
files are gone); `words` say why for the last three, and `sent` is the bytes
the controller has. `update` in the builds list is the controller's last one.
The live event `update` carries its state as `value`, its id as `name` and
`sent` as `driver`, at most once a second while it goes. One that was going
when the link ended waits again, and goes from its start once the controller
is back.

A display: `{thingId, thingName, online, device, title, driver, driverTitle,
width, height, round, mono, dashboardId, timeZone, timeZoneKnown, state,
picture, drawnAt, bytes, shownSince, drawnBy, rebuild, twin}` - `state` one of `shown`, `sending`,
`offline`, `wiring` (its controller does not run its wiring yet), `no_key`
(never set up), `too_big` and `unusable` (its controller refused the
picture); `picture` the CRC32 of the frame, in hex. A time zone is one this
server knows (400 `bad_request` else; `offset`, `january`, `july` in
minutes); one it no longer knows is drawn in UTC, and the panel says so.

A controller whose firmware was built with a display's screen draws it itself
(../docs/PROTOCOL.md 8.1): `drawnBy` is `controller`, the server sends it the
screen's settings instead of pictures, and `shown` means it runs the newest of
them. Once it runs them, the server sends it what only the server knows for
that screen, as values: the other controllers' values on it when they change
(8.2), and its histories in whole steps of the clock, recounted at most every
`Screens:GraphEveryMinutes` (8.3). When the display's dashboard is laid out again, the firmware's layout is
an older one: `rebuild` is true and the server draws it (`drawnBy` `server`)
until the controller is built again. A screen of more than 24 tiles cannot be
built (413 `too_big`), and no display is given one (400 `bad_dashboard`, also
when a dashboard a display shows would grow past 24); `build.h` of a controller with no display is 404.

The panel draws a screen that its controller draws itself with the same C,
built to WebAssembly: the screen's twin (../docs/ARCHITECTURE.md 11.3,
../firmware/twin). `twin` gives the bytes the controller has, in base64: the
wiring as it is sent (../docs/PROTOCOL.md 6), the screen as `built.bin`
gives it, and the other controllers' values and the histories as they are
sent (8.2, 8.3; empty before the first). With them come the controller's own
values as the server last heard them, whether it is online, and the server's
time. A display's `twin` is the version of these bytes - the CRC32s of the
wiring, the layout, its settings, and the values and histories - and `""` when
the server draws the screen. The page reads `twin` again only when that
version changes; the controller's own values come with the live events.

The panel's screen editor (`screen.html`, ../docs/ARCHITECTURE.md 11.4) draws
a screen before it is saved: `draft` takes a dashboard as `PUT
/api/dashboards/{id}` does and answers what `twin` would for the display
showing it, with the same rules (400 `bad_dashboard`, the first problem with
its tile's number) and 24 tiles at most (400) - but a tile whose value is gone
(its controller no longer here, or no such value now) is drawn as the display
draws it, and `gone` says the first of them as a save would refuse it (`null`
when there is none): a screen saved before its value went opens in the editor.
Nothing of it is saved, drawn for the display or sent to its controller. `layout` is the layout's key, in
hex (11.2: the grid and each tile's kind and place, not its words or its
values), and `held` the one the controller's firmware holds: `""` when it holds
none, `null` when the controller has not said since the server started. The
same key, and the screen as saved goes to the controller as settings; another,
and the server draws it until the controller is built again.

## 7. The database

PostgreSQL through Entity Framework Core 9 (Npgsql), `Owlos.Infrastructure/Data`:

- **OwlosDb** maps every table by hand: snake_case names, enums kept as words
  (`'active'`, `'admin'`, `'float'`) with CHECK constraints, the indexes the
  queries need. Tables: users, identities, sessions, tokens, bans, activity,
  admin_totp, login_locks, things, thing_properties, readings, thing_links,
  dashboards, screens, firmware_builds (a build's record outlives its
  controller: who built what).
- **All times are UTC** (the clock gives UtcNow; Npgsql keeps `timestamptz`
  and refuses another offset).
- **One store a port** (EfUsers, EfThings, EfReadings, ...): singletons that
  take a short-lived context from `IDbContextFactory<OwlosDb>` for each call;
  `ExecuteUpdate` / `ExecuteDelete` where a change must be one statement
  (a one-time token taken, a lock counted).
- **Migrations** live in `Data/Migrations` and are applied at every start
  (DatabaseStartup, before anything else; `admin create` too). A new one,
  from the `server` folder:

  ```
  dotnet ef migrations add <Name> --project Owlos.Infrastructure --startup-project Owlos.Infrastructure --output-dir Data\Migrations
  ```

  The tools build the model from OwlosDbDesignFactory and open no database.
  Read the new migration before it goes in; and check that
  `OwlosDbModelSnapshot.cs` stayed in `Data/Migrations` (given `--namespace`,
  an older dotnet-ef put it in a folder of its own).

## 8. Running and testing

- **The development database**: `DB.BAT start` unpacks PostgreSQL 17 into
  `.pgdev\` (bin, lib and share only) from the official Windows binaries zip,
  which goes in `.pgdev\download\postgresql-17.11-5-windows-x64-binaries.zip`
  (postgresql.org/download/windows); makes the databases `owlos` and
  `owlos_test` on localhost:5443 with a random password, and writes the
  connection into the user-secrets (`Db:Connection`). No service, no install;
  `DB.BAT stop`, `DB.BAT status`. `.pgdev\` and `data\` are not in git.
- **The secrets** of development: `tools\secrets.ps1 ensure` makes the pepper
  and the admin key in the user-secrets (`owlos-server`) when they are
  missing - RUN.BAT calls it. It never prints a value.
- **Firmware for the panel**: `..\firmware\BUILD.BAT <chip>` (or `all`) builds
  the firmware with ESP-IDF 5.5 and, when the build comes right, copies its
  parts to `web\firmware\<chip>\` with a `manifest.json` (`tools/FirmwarePack`,
  offsets from the build's flash_args); **Set it up over USB** writes them
  from there. A chip with no build there is said in the dialog, with the
  command that makes it (../firmware/README.md).
- **The screens' drawing** (`native/`): Owlos.Render builds the firmware's
  `owl_gfx` and `owl_screen` into the library it draws with - `owlscreen.dll`
  by `native\BUILD.BAT` with Visual Studio 2022's C++ tools on Windows,
  `libowlscreen.so` by `native/build.sh` with `cc` on Linux - whenever one of
  their C files is newer than the library, and puts it beside every program
  that draws. So a server build needs a C compiler besides the .NET 9 SDK.
  The library is for the system the server is built for and is built on it
  (native/README.md): the server is published on the machine it runs on,
  `dotnet publish -r linux-arm64` on an ARM Linux one; on Windows a publish
  for Linux stops and says so.
- **RUN.BAT** starts the database, then the server in Development on 8845
  (`RUN.BAT 8846`: on 8846), the controllers' UDP on the same number, with
  the pages of `web\` and its files in `data\`, and the repository's
  `firmware\` as the sources it builds firmware from.
- **The server's firmware builds** (../docs/ARCHITECTURE.md 11.4):
  `Firmware:Sources` names the firmware folder, and the server runs its
  build script - `BUILD.BAT` on Windows, `build.sh` elsewhere - with
  ESP-IDF 5.5 (`Firmware:Idf`, `Firmware:IdfTools`; empty:
  `esp\v5.5\esp-idf` and `.espressif` in the home folder of the server's
  account), one build at a time, `Firmware:Minutes` at most each. The
  script sees the system's environment only (PATH, the temp and home
  folders, ...), never the server's settings, and `OWL_BUILT` and
  `OWL_BDIR` tell it where the screens are and where it builds. In
  `Firmware:Work` (empty: `data\firmware\`): a build folder per chip,
  kept between builds (the first build of a chip compiles ESP-IDF, minutes;
  the next ones what changed), the screens of each key, every finished build
  by its key, and the logs. A finished build, its screens and its log go
  once no build has started or taken it for `Firmware:KeepDays` (30) -
  unless it is going over the air to a controller, which may be offline for
  longer; building it again later compiles it again. A log that cannot be
  written (a full disk) loses its lines, and the server goes on. Settings
  without `Firmware:Sources`: the panel says the server builds no firmware.
- **A build runs as the server's account**, what the firmware's sources and
  ESP-IDF say. So on Linux the server makes itself not dumpable at its
  start: its `/proc/<pid>/environ` and memory are root's, and no process of
  its account reads its settings or keys there. The .NET diagnostics socket
  is the other way in, closed from outside only: run the server with
  `DOTNET_EnableDiagnostics=0` in its service - the start report warns when
  it builds firmware and the socket is open. And give the server an account
  of its own that runs nothing else.
- **Unit tests** (`tests/Owlos.Tests`): every use case with the ports in
  memory and a clock that moves when told - accounts, lockout, the guard,
  the admin, things, reports, wishes, the history, the clean-up, wirings and
  the catalog, dashboards, the displays' drawing and frames - the protocol
  (every message, the sealing), the UDP gateway end to end with fake boards
  (sessions, wishes, transfers, children, a display's frames), the
  firmware's builds (the queue, the cache, the limits, the builder with a
  stand-in for BUILD.BAT: its environment, its files, its log, a build too
  long) and the server's own pieces (authentication, CSRF, headers, body
  limits).
- **ServerRig** (`tests/ServerRig`): the whole server, built and started on a
  free port against `owlos_test` (never `owlos`: it empties its database
  first), with settings of its own only. It checks the start's refusals, the
  headers, an account from register to delete, a board from enrolment to a
  replaced token - reports, wishes, the history, refusals, another person's
  404s - a controller over UDP (HELLO to goodbye, a wish at once, a wiring by
  transfer, a restart, its links, the live stream), a display (its first
  picture as a frame, the zones, its PNG, another person's 404s), the
  panel's reads (strips, cards, series), dashboards, the lockout and the
  guard, a restart (what PostgreSQL keeps), the C board (owlpc from
  ../firmware/pc, when Visual Studio's C++ tools are there: its wiring, a
  wish, its display's picture pixel for pixel, 15 in 100 packets lost, a
  screen it draws itself with the server's settings, another controller's
  value and the histories, and that screen's twin for the panel), a firmware
  build with a stand-in for BUILD.BAT and ESP-IDF (its log as it is made, its
  files, the same inputs at once, another person's 404s), the
  admin with key, address and TOTP, and at the end reads every table back:
  no address typed and no board's token is anywhere in the database or the
  log. It prints PASS / FAIL a check and stops only the server it started.
- **On Linux** the time zones of the displays come from tzdata (a slim
  container image needs the package); their pictures are drawn by
  libowlscreen, which Owlos.Render builds from the firmware's C with the
  system's C compiler (`cc`, from build-essential), so no fontconfig and no
  system fonts are needed. On Windows the zones have Windows' own names
  (the server runs with invariant culture data, which has no IANA names
  there): the panel offers what the server knows.

## 9. The panel demo

`dotnet run --project tests\PanelDemo -c Release -- --port 8847` is the panel
with a house in it, to look at its pages: the whole server in that one
process on localhost - the pages from `web\`, the controllers' UDP on the
same port number - with its own database `owlos_panel`, dropped and made
anew at every start (never `owlos`). It registers a person (a new password
at every start, in `data\panel\demo.txt`), adds the controllers of DemoHouse
and wires them as a person does in the panel, runs each as a fake board
(tests/FakeBoard) whose numbers move, makes up a past (DemoHistory: a week
of each one's links, a day of readings) for the strips and the graphs, lays
out the Home dashboard, and
gives the hall's displays their pictures: its 480x320 panel shows Home, its
round one and the living room's OLED the clock, at this machine's time. The
garage says goodbye a minute in; the workshop was never set up. **Build** on
a controller's page builds a real firmware, with this computer's ESP-IDF 5.5
and the repository's `firmware\`, in `data\firmware-demo\`, which stays
between its starts: the first build of a chip compiles ESP-IDF, minutes, and
a build made before comes at once. Ctrl+C ends it all.
