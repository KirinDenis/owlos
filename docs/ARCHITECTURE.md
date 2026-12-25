# OWLOS: how it is built

This is the map of the new OWLOS: what the pieces are, how they talk to each
other and where each one lives in this repository. The bytes of the board
protocol are in [PROTOCOL.md](PROTOCOL.md). The server's own manual (settings,
accounts, protection, its HTTP API) is [server/README.md](../server/README.md).
Sections 1 to 10 are the OWLOS being built now (the controller's side of the
partner and of the gateway is still to come); section 11 is the road beyond
it, decided in talk and not built yet.

## 1. The picture

```
  a browser                          the OWLOS server                       a controller
  (the panel, Bootstrap)             (C#, PostgreSQL)                       (ESP32, OWLOS firmware)
 +--------------------+  HTTPS     +-------------------------+  UDP 8845  +----------------------------+
 | controllers, values|<---------->| accounts, controllers,  |<---------->| its devices on its pins:   |
 | graphs, dashboards,|  JSON, SSE | values, history, wiring,|  sealed    | sensors, actuators, panels |
 | wiring, displays   |            | dashboards, screens     |  packets   |                            |
 +--------------------+            +-------------------------+            | UART: a partner board      |
                                                                          |   (Arduino...) - more pins |
                                                                          | ESP-NOW: child controllers |
                                                                          |   that have no WiFi of     |
                                                                          |   their own                |
                                                                          +----------------------------+
```

Three programs, one idea each:

- **The controller** runs the drivers of the devices wired to it, says what
  they read, does what it is told, and shows on a display what the server
  draws. It holds no web page and no logic of its own: one firmware for every
  board of a chip, told by the server what is wired where.
- **The server** keeps everything: who owns which controller, what each one
  has and says, the history of every number, the wiring, the pages. It is the
  only one that talks to both sides.
- **The panel** is the person's view of it all in a browser: plain pages,
  Bootstrap, no build step.

## 2. The words

These words mean the same thing in the code, the protocol, the panel and this
document.

| Word | What it is |
|---|---|
| **controller** | One board with the OWLOS firmware (ESP32, S2, S3, C3, C6). It belongs to one person, has a name, a secret key and a record of when it was online. In the code: `Thing`. |
| **device** | Something wired to a controller: a DHT22, a relay, a button, a display. A device is one **driver** on certain **pins**. It has an id of its own (`dht1`, `kitchen_relay`). |
| **value** | One thing a device reads or takes: `dht1.temperature`, `relay1.on`. It has a type (text, int, float, bool), a unit and an access: *read* (only the controller says it) or *write* (a person may set it). In the code: `ThingProperty`. |
| **reading** | One number of a value at one moment - the history behind a graph. |
| **wish** | A value a person has set and the controller has not yet carried out. A wish is never shown as the value: the panel shows both until the controller reports it done. |
| **wiring** | The list of a controller's devices: driver, pins, options. Made in the panel, kept by the server, sent to the controller, which runs it. |
| **partner** | A second board joined to a controller by a UART wire - an Arduino with the sensors, say, while the ESP32 does the network. A partner is more pins of its controller: in the panel its devices are the controller's devices, marked "on the partner". |
| **gateway**, **child** | A child is a full controller that reaches the server through another one, its gateway, over ESP-NOW radio - a dozen controllers in a flat, one of them on the WiFi. |
| **display** | A device that shows pictures. The server draws them; the controller only shows them. |
| **screen** | What a display shows: a layout made in the panel for that display's size. |
| **dashboard** | A page of a person's own: the values they chose, as numbers, gauges, graphs and switches. |
| **link** | One stretch of time a controller was online: from its HELLO to its last packet, with how it was connected and why it ended. |

## 3. One firmware, the wiring from the panel

Every board of a chip family runs the same firmware with every driver in it.
What is wired to which pin is not built in: the person tells the panel, the
server checks it and sends it to the controller, the controller keeps it in
its flash and runs it. Changing a sensor's pin is an edit in the panel, not a
new build.

The server checks every wiring against the chip before it goes out:

- the pin exists on that chip and can do what the role needs (an output, an
  analog input, a pull-up);
- the pin is not the flash's, not the USB's, and not used by another device
  (an I2C bus is shared on purpose: devices on one bus share its two pins);
- a pin with a catch (a strapping pin, an input-only pin, the serial
  console's) is allowed, with the catch said next to it; an analog input is
  offered only the ADC1 pins (ADC2 reads nothing while WiFi is on).

The drivers and the chips are described once, in [catalog/](../catalog): the
server checks against it, the panel builds its forms and pin pickers from it,
the firmware has the same driver names.

A board made with its devices on pins of its own - the OWLOS Air Quality, an
ESP32 with a display, eCO2 and TVOC, temperature and humidity, gas and light
sensors; LCDWIKI's E32R35T, an ESP32 with a 3.5-inch display - is a wiring
written once in catalog/boards.json. Picked as the
**Board** when a controller is added (or from an empty wiring), its devices
fill the wiring in; after that it is a wiring like any other. The server
checks each board at its start as it checks a wiring, so one that does not
fit its chip stops the start. A controller that cannot start a
device (the sensor does not answer, the pins are wrong for it) says so in that
device's `state` value, and the panel shows it next to the device.

A controller boots with its actuators in their safe state (a relay off), and
goes back to it when a device is removed from its wiring.

The firmware reaches a board from the panel: **Set it up over USB** writes the
firmware built for the board's own chip (esptool-js over Web Serial, the parts
the build made: firmware/README.md), then hands the board the WiFi and its
setup line over the same cable (PROTOCOL.md 11) and watches it come online.
The chip the board says it is becomes the controller's chip at its first
HELLO.

## 4. How a controller talks to the server

The transport is ViewOwl's UDP delivery, which has run for a long time on real
displays: its 15-byte header with a magic number, its windowed Go-Back-N
transfer of chunks (8 in flight, 500 ms, 3 tries), its palette+LZ4 frames.
OWLOS adds what a controller with relays needs on an open network, and the
messages of values:

- **Sealed packets.** Every packet but one kind of error is encrypted and
  signed with AES-128-GCM. The keys of a link come from the controller's
  secret and two random numbers, one from each side, so a packet copied from
  the air opens nothing and cannot be played again.
- **One session per link.** HELLO starts it: the controller says who it is,
  what chip and firmware it runs, why it last restarted, which wiring it has.
  WELCOME answers with the time, the intervals and the wiring the server
  wants it to have.
- **Values by number.** The controller first DECLAREs its values (names,
  types, units) - once, and again only when they change. Then each REPORT is a
  few bytes: a value's number and its value. The answer to a report carries
  the wishes still open.
- **Wishes go out at once.** When a person flips a switch, the server sends
  SET to the controller right away - the link is kept open by the controller's
  PING every 20 seconds, through any home router - and the controller's next
  report shows it done.
- **Transfers** (a wiring, a display's frame) go in chunks as in ViewOwl,
  each checked by a CRC32 at the end.
- **Through a gateway**, a child's packets travel inside its gateway's
  packets (FORWARD). The child seals them with its own key: the gateway carries
  them and cannot read or change them.

A controller may also report over HTTPS (`POST /api/thing/report`, its key as
the bearer token): for scripts and boards without the OWLOS firmware. The UDP
protocol is the controller's own way.

## 5. Online, offline and the controller's record

A controller is **online** while its packets come. It is **offline** after 60
seconds of silence, or at once when its link ends any other way: it said
goodbye, it got a new key, the server stopped. Its next HELLO makes it online
again. Each link is kept:

- when it began and when it ended, and why: the controller went silent, said
  goodbye, restarted (and why - power on, the reset button, a crash, a
  watchdog, a brownout), or the server restarted;
- how it was connected: directly over WiFi (network name, access point, channel,
  signal) or through which gateway; its own address in the home network;
- its firmware and how many times it has booted.

From these the panel draws a controller's last day and week as a strip
(online, offline, restarts), counts the drops and the restarts by reason, and
says the time online in per cent. The controller's own health - WiFi signal,
free memory, time since boot, the chip's temperature - comes with each PING
and is kept as the values of a built-in device, `sys`, with the same graphs as
any sensor.

The address a controller's packets come from on the internet is never kept:
the server holds it in memory to answer, and forgets it with the link.

## 6. The server

C# on .NET 9, ASP.NET Core minimal API, PostgreSQL through EF Core. The
projects depend inwards: the Domain and the Protocol on nothing, the
Application on both, the Infrastructure and the Render on the Application, and
the Server - which puts them together - on all of them (server/README.md 1):

| Project | What it holds |
|---|---|
| `Owlos.Domain` | The entities and their rules: controller, value, reading, link, device, dashboard, screen. No I/O. |
| `Owlos.Protocol` | The board protocol: packets, sealing, messages, the wiring's bytes. No I/O, no other package - the fake board and the tests use it too. |
| `Owlos.Application` | The use cases (a report, a wish, a device added) and the ports they need. |
| `Owlos.Infrastructure` | PostgreSQL, the mail, the keys. |
| `Owlos.Render` | Drawing a screen to pixels with the controllers' own C (`owlscreen`, from `server/native`) and packing them as ViewOwl frames. |
| `Owlos.Server` | HTTP, the UDP gateway, the live events, the pages. |
| `tests/FakeBoard` | A controller in C#: the board's side of the protocol over real UDP. The tests and the rig drive it; run alone it reports made-up values to a server. |
| `tests/PanelDemo` | The panel with a made-up house: the whole server, fake boards, a past, displays (server/README.md 9). |

The UDP gateway is a hosted service in the server: one socket, one receive
loop that never waits on the database, a session per link. It calls the same
use cases as HTTP: a report over UDP and a report over HTTPS end in the same
code.

Live changes reach the panel as server-sent events (`GET /api/live`): a value
changed, a controller went online or offline, a wiring taken, a display shown a new
picture. No WebSocket, no library.

## 7. The panel

Plain HTML and JavaScript modules in `server/web`, Bootstrap 5.3 kept in the
repository (the site's policy loads nothing from elsewhere), graphs drawn in
SVG by its own small code. Its words, numbers and dates are English
(`LOCALE` en-GB), whatever the browser's language. The side bar holds
Controllers, the person's dashboards by name with **New dashboard** under them,
and Account at its foot. The pages:

- **Controllers** - all of the person's controllers, the state of each first:
  online or offline and since when, the signal, the number of devices, a
  problem if there is one, and a strip of the last 24 hours online.
- **A controller** - its devices with their values live (a sparkline of the
  day under each number, a switch for a relay), the **wiring** (add a device:
  pick the driver, then the pins from the chip's own pins), the **connection**
  record (the strip, the drops, the restarts), its settings (rename, a new key,
  delete). Each value's day is a link to its own page.
- **A value** (`value.html`) - its history over an hour, a day, a week or a
  month (steps of 1 minute, 5 minutes, 30 minutes, 2 hours): the line of the
  steps' averages over a band from their lowest to their highest, a gap where
  there was no reading; the span's lowest, highest and average (each step
  weighed by its readings); for a switch, the share of the time it was on.
  The same steps as a table, and as a CSV file (times in UTC, ISO 8601). The
  server counts the steps (`GET /api/things/{id}/series` with `driver` and
  `name`), so a month is 360 rows, not 40,000 readings.
- **A dashboard** (`dashboard.html`) - a page of one's own: tiles on a grid
  of 1 to 12 columns, 144 px a row (up to 24 rows, 48 tiles), each a number
  with its day, a gauge between two ends, a graph over a span, a switch, a
  text or the clock, of any of the person's controllers; live like the
  controller's page. **Edit** lays it out: choose a tile, then change it, move
  it (the arrow keys too) or take it away; a free cell adds one there; nothing
  is kept until **Save**, and the server checks the whole layout (no tile off
  the grid or on another, every value one of the person's). **Full screen**
  is for a tablet on the wall: the tiles fill the screen, their words grow
  with them, the screen stays awake (the Wake Lock, where the browser has
  it), nothing flashes; `?kiosk=1` opens a dashboard so. On a phone the tiles
  stand in one column, in reading order.
- **Displays** - what each display shows: a screen made for its size, with a
  preview that is the very picture the server sends (section 8). **Edit the
  screen** (**Lay a screen out** on a display that shows the clock) opens its
  editor.
- **A screen** (`screen.html`) - a display's screen editor (11.4). The glass
  is the screen's twin: the controller's own C draws the screen as it is laid
  out, at whole pixels and as many times its size as there is room for. A tile
  is chosen there, and moved or sized by the pointer or the keys (the arrows
  move it, with Shift they size it, Delete takes it away); a free cell, marked
  +, adds one. The side holds the chosen tile's form - what it shows, which
  value, its title, its ends or its span - and the glass follows it as it is
  typed. A screen is a dashboard, kept by **Save**; a display that showed the
  clock gets a dashboard of its own. Under the glass: what the server found
  wrong (a tile whose value is gone is drawn as the display draws it, and
  **Save** waits until it is chosen again), a tile too small on the display to
  show anything (under 12 pixels either way), whether the controller's firmware holds this layout, and the
  firmware's card, whose **Build** waits while there are changes not saved. A
  display lays out 24 tiles at most: a dashboard of more is shown on none, and
  one a display shows keeps to 24.
- **Account** - name, password, sessions, mail links.

**Set it up over USB** - offered right after a controller is added, and on
the page of one that has never connected - is a dialog of four steps, the
step it is on said above them:

1. **Connect**: the browser's own list of ports. The panel asks the board who
   it is; one that runs no OWLOS is asked through its chip's ROM loader.
2. **Firmware**: written when the board has none or another version, kept
   when it runs the panel's own (the person can write it again). Erasing the
   whole flash first is a box the person ticks, never ticked for them; while
   the firmware is written the dialog cannot be closed.
3. **WiFi**: the network and its password, sent over the cable with the
   setup line. The server never sees the password.
4. **Online**: the board's own words - joining the WiFi, its address, the
   server's answer - until it is online.

Each failure says what to do next: hold BOOT and press RESET, a 2.4 GHz
network, the password again, a firewall on the UDP port, a server name the
board cannot reach. It needs Web Serial (Chrome or Edge, on https or
localhost); elsewhere the panel says so and gives the steps by hand.

The panel follows the seven principles of ISO 9241-110 and WCAG 2.2 AA:

| Principle | In the panel |
|---|---|
| Suitable for the task | The first screen answers "is everything working?" - state before detail. |
| Self-descriptive | Every value has its unit and its age ("21.5 °C, 12 s ago"); offline says since when; a wish says it is waiting for the controller. |
| Conforms to expectations | Bootstrap's conventions; one colour, one meaning: green online, grey offline, amber stale, red a fault. |
| Learnable | An empty page says what to do next ("No devices yet: add one - pick the driver, then the pins"). |
| Controllable | Nothing changes without the person; a long action can be cancelled; the panel never hides the controller's own word. |
| Robust to errors | The pin picker cannot make a conflict; a message says how to fix, not only what is wrong; deleting asks for the name. |
| Engaging | Calm and tidy; the dashboards are the person's own. |

Keyboard everywhere, labels on every control, contrast at AA, nothing told by
colour alone.

## 8. Displays: the server draws

A display controller needs no drawing code of its own. The server draws a
screen - numbers, gauges, graphs, a clock - at the display's size, packs the
picture as a ViewOwl frame (a palette of up to 255 colours and the pixels as
LZ4 blocks: a dashboard of nine tiles at 480x320 is about 19 KB, a clock on
a 128x64 OLED 650 bytes) and sends it when it changes (PROTOCOL.md 8). The
controller decodes it in strips straight to the panel.

So one controller can gather the readings and another, flashed with the same
firmware and only a display in its wiring, can show them. A display shows one
of the person's dashboards (section 7), drawn at the display's size: the same
tiles as in the browser, any values of any of the person's controllers. A
display with no dashboard chosen shows a clock.

**How a picture is drawn** (`server/Owlos.Render`): with the controllers'
own C, `owl_gfx` and `owl_screen` (section 11.2), built into the server as
the library `owlscreen` (`server/native`). The server makes the picture's
words and hands it over; the C lays it out and draws it, as a controller
built with the screen draws it, so the two pictures are one.

- **The look** is the one of OWLOS Air Quality UI and Flight Radar: dark
  glass with a grid, chamfered plates with lit corners, the radar's HUD
  gauge, smooth graphs, its colours with one meaning each, and a band at the
  top with the dashboard's name and whether its controller is online.
- **The letters** are the house's: Cascadia Mono (c) Microsoft, SIL Open Font
  License 1.1, as the Air Quality UI baked it, for the figures and the words,
  and the 3x5 pixel font of the OWL FLY games for the names and marks. Every
  figure stands in a cell of one width, and a tile's number takes its size
  from a reference, not from its own figures, so a value or the clock keeps
  its size and its place while its figures change. A letter the faces lack
  (Chinese, say) is drawn as `?`.
- **A round display**: a dashboard of one tile stands centred in the circle;
  one of several tiles is laid out in the square inside it.
- **A one-colour display**: lit lines and letters on black, every pixel
  lit or dark (lit from half of full brightness).
- **The time zone** is each display's own, for its clock and its graphs'
  times: one of the zones the server's system knows - IANA names on Linux
  (from tzdata: a container needs the package), Windows' own names on
  Windows. The panel offers them, this browser's time first.

**When it is drawn** (`ScreenWorker`, a second at a time):

- at once, when the person chooses what it shows, or when its controller
  comes online running its wiring;
- when a value it shows changes, at most every `Screens:DrawEverySeconds` (10);
- at each new minute while it tells the time (a clock, a value's age);
- every `Screens:GraphEveryMinutes` (5) whatever happens: its graphs move on.

A picture goes to the controller only when it differs from the one the
display shows, and a refused one never again; an offline controller keeps
its last. A picture that fails to draw pauses that display for a minute and
is written to the log once a minute at most.

**The Displays page** lists every display of the person's controllers: the
picture as it was sent (at whole pixels: a small OLED two or three times its
size), how it stands (shown, sending, offline, waiting for its wiring, too
big), and its two choices - a dashboard or the clock, and the time zone -
each kept as soon as it is made. A controller's page links each of its
displays there.

## 9. Security

- A controller's secret is 32 random bytes, shown once when it is added (as
  part of its setup line) and kept by the server sealed (AES-256-GCM, a key
  from the server's pepper) - a copy of the database opens no controller.
- Every packet is sealed (section 4); a HELLO is refused if it is older than
  the last one accepted; an unsealed error is the only plain packet, and it is
  never larger than the packet it answers.
- The UDP gateway counts what comes outside a session - HELLOs, packets of a
  session it does not know - per network in memory (an IPv4 address, an IPv6
  /64) and drops a flood; a child's HELLO in a FORWARD counts against its
  gateway's address. A session's own packets open with its key and are never
  counted, so a flood from a board's own address does not cut the board off;
  and a controller's mistakes never block an address (server/README.md 3, 6).
- People's side is the server's account system: verified mail, sessions,
  lockouts, the IP guard, the admin behind a key, an allow-list and TOTP.
- The panel's pages may use the serial port and no other device of the
  browser's (Permissions-Policy: `serial=(self)`; the camera, USB, HID,
  Bluetooth and the rest off), and only when the person picks the port.
  Setting a board up over USB makes it a new key first, so a setup line
  given out before stops working. The WiFi's password goes from the page to
  the board only; neither it nor the controller's secret is ever said back.
- A firmware over the air is taken only when the server's firmware key signed
  it (docs/PROTOCOL.md 12): ECDSA P-256 from the pepper, held in the server's
  memory only, never seen by a build. Whose key a board takes - its signer -
  reaches it over the USB cable only, and nothing from the network changes it:
  a setup line given out opens a session, but sends no firmware. Each one is
  signed for one controller - on any other it does not hold - and a board
  takes no older OWLOS over the air.

## 10. Where things are

| Folder | What |
|---|---|
| `server/` | The server, its tests, its rig and the panel (`server/web`). |
| `catalog/` | The drivers and the chips, shared by the server, the panel and the firmware. |
| `firmware/` | The ESP-IDF firmware for the ESP32 family (firmware/README.md). |
| `server/web/firmware/` | Each chip's firmware as the panel writes it, copied there by `firmware/BUILD.BAT`; not in git. |
| `partner/` | Not made yet: the partner's firmware for an Arduino on the UART. |
| `docs/` | This map and the protocol. |
| `OWLOS/`, `OWLOSAdmin/`, ... | The first OWLOS (Arduino firmware, the Windows admin): kept as a reference, not built or flashed. |

## 11. Where it is going

Decided in talk, not built yet: the shape the next steps keep to.

### 11.1 Sources, stores, actuators

Everything OWLOS handles is one of three things:

- a **source** says values: a sensor on a controller (a DHT22), a button, a
  touch on a screen, a web service a controller asks (planes, weather, ships);
- a **store** keeps values over time: the server's database, the history
  behind every graph (section 7);
- an **actuator** does something with values: a relay, a buzzer - and a
  display, which shows them.

A touch screen is both: an actuator, because it shows, and a source, because a
touch is a value like a button's press. A tap on the screen's twin in the
browser (11.3) is the same source from another place, not a special case.

Where a value on a screen comes from depends on its time. **Now** comes
straight from its source: a sensor on the same controller shows at once, with
no network. **The past** - a graph of the day - comes from the store, since a
controller has no room for history. Every value on a screen shows its age, as
in the panel (section 7): a number that stopped coming must look stopped, never
live.

### 11.2 The controller draws its own screen

Today the server draws (section 8). Next, the controller draws, with the
renderer of OWLOS Flight Radar (its `core/gfx.c`, MIT, taken as a copy): a
software renderer in strips of rows, with no whole frame in memory, so it runs
on an ESP32 without PSRAM - about 200 KB of memory stays free while it draws on
the 2.8" CYD, measured in the radar's `decomposition/gfx-three-targets`. Its
board files and panel drivers cover the radar's 19 builds, from a round 1.28"
to a 10.1".

Why the controller: an alarm shows at once, with no trip to the server, and
stays when the WiFi drops - the network is what failed the first OWLOS. Only
values travel, never pictures. The server's pictures (section 8) stay as one
element among the others, for what only the server can draw (a month's graph,
say).

Two things change from sections 1 and 2. The controller holds its screen, not
only the pictures the server sends. And a touch on its own screen sets a value
there and then - a relay goes on with no server - and the controller reports
the change as it reports any other.

**Built so far.** The server draws its pictures with the controllers' own C
(section 8), so a screen looks the same whoever draws it. A display's
dashboard can be built into its controller's
firmware (the component `owl_built`, docs/PROTOCOL.md 8.1): the server writes
the header (`GET /api/things/{id}/screens/build.h`), `firmware/BUILD.BAT`
builds with it (`OWL_BUILT`), and from then on the server sends that screen's
settings, never its pictures. The controller draws its own values as they
come, the clock and the texts. What only the server knows comes from it as
values too (docs/PROTOCOL.md 8.2, 8.3): another controller's values as they
change, at most every 10 seconds, and the histories in whole steps of the
clock, recounted every 5 minutes, that the controller draws with its own
value as it is now. A touch is not built yet.

### 11.3 One screen, two faces

The C that draws on the controller is built to WebAssembly as well, and the
panel shows the controller's screen with it: the screen's twin. Flight Radar
does this today over USB (its `web/`).

- What travels is state, not pixels: the controller sends its values and its
  screen's events over its link (section 4), the server passes them to the
  browser with the live events (section 6), and the browser draws them with the
  same code. A tap in the browser goes back to the controller through the
  server.
- A tap in the browser is an ordinary write, with the person's rights: it opens
  no way to an actuator around them.
- The twin shows what the code draws, not the glass: a panel's colours or its
  mirroring need a camera.
- Not decided: whether the browser follows the glass (a page opened in the
  browser opens on the controller too - for helping a person with their board)
  or looks at the same values its own way, as a dashboard does. Perhaps both,
  as two modes.

**Built so far.** The panel's Displays page draws a screen that its
controller draws itself with the controller's C, built to WebAssembly
(`firmware/twin`). It draws from the bytes the controller has: its wiring, the
screen as its firmware holds it, and what the server sends for it. The
server gives them in one answer (`GET /api/things/{id}/screens/{device}/twin`),
which the page reads again only when they change. The controller's own values
come with the live events, and the clock turns in the page. The picture is
the controller's pixel for pixel: a check on the PC draws a screen both ways.
When the browser cannot run the module, the card shows the server's picture.
The twin is only looked at for now: a tap waits for the controller's own
touch (11.2). The question of following the glass waits too, since a built
screen has one page.

### 11.4 The firmware, built by the server

The person makes a screen in the panel's screen editor: the elements, where
they stand, which values they show. **Build** makes a firmware of exactly that,
and the panel writes it over USB (section 7) or over the air.

- **Built or set.** The structure is built: which elements, where, their code.
  The values are settings, sent as the wiring is (section 3): a threshold, the
  units, the colours, which value a dial shows. A new threshold is no reason to
  build.
- **The sources in git on the server.** Every build knows its commit and can
  be made again; the controller says which build it runs.
- **A cache of builds.** The same inputs - the sources, the board, the chip,
  the ESP-IDF version - give the same key and the same file, made once; a
  change compiles only what changed.
- **Seen before it is written.** The same sources are built to WebAssembly
  too, so the editor shows the firmware's real screen before anything goes to a
  board.
- **Over the air, safely.** The partition table has two app slots already
  (`firmware/partitions.csv`). A new firmware must reach the server within a
  set time, or the controller goes back to the slot it came from (ESP-IDF's
  rollback); and it takes only a firmware the server has signed.
- **No outside service.** The server builds by itself. A GitHub fork that the
  server fills and whose Actions build is a later, second way, never the only
  one.

**Built so far.** **Build** on a controller's page (`POST
/api/things/{id}/builds`) makes the OWLOS firmware for its chip with its
displays' screens built in (11.2). The server builds it itself, from the
repository's own firmware folder (`Firmware:Sources`) with its own
`firmware/BUILD.BAT` (`build.sh` off Windows) and ESP-IDF 5.5. The key is a
SHA-256 of what the build reads: the sources' files, the chip, the ESP-IDF
version and the screens. A key built before gives its firmware at once and
costs nothing; each chip keeps its build folder, so a change compiles only
what changed. The firmware says which build it is, in its HELLO and over USB:
`0.1.0+3fa2c1d09e8b`, the first signs of its key (`firmware/main/build_id.h`).
The build's record keeps the sources' commit, and whether they had changes not
committed. One build runs at a time, the others wait; a build that waited is
built from the sources as they are when its turn comes, and its key, version
and commit are taken again then; a person has one on its
way and `Firmware:PerDay` in 24 hours, and every build belongs to an account
(11.5). The script sees the system's environment only, never the server's
settings. Its log, which the page follows as it is made (`GET
/api/builds/{id}/log`, server-sent events), names none of the server's
folders. A finished build goes to the board over USB from the panel - only the
firmware, and the board keeps its WiFi and its setup line - or over the air
(`POST /api/builds/{id}/send`, docs/PROTOCOL.md 12) to a board that was given
the server's signer over USB once. It goes in the controller's own session,
signed as it goes; the controller writes it into its other app slot as it
comes, checks the signature, restarts into it on trial, and keeps it once it
reaches the server - or, after 5 minutes or a restart on the way, goes back to
the firmware it had (ESP-IDF's rollback). The panel follows it: waiting,
sending with its bytes, written, then running or gone back.

The screen editor (section 7) lays a display's screen out on its twin. Each
change goes to the server as a draft (`POST
/api/things/{id}/screens/{device}/draft`): the screen as its controller would
draw it, the bytes of the twin's answer, with the rules of a saved dashboard
kept; nothing is saved, drawn for the display or sent. The page draws it with
the controller's C, which says too where its cells stand (`twin_cells`), so a
tile's marks lie on its very pixels. The draft names its layout (11.2's key) and
the one the controller's firmware holds: the same, and a change is a setting,
sent once it is saved; another, and the server draws the screen as pictures
until the controller is built again. **Build** takes the screen as saved. Not
built yet: the closed box of 11.5, which only a person's own code would need.

### 11.5 What a build may hold

For now only OWLOS's own components: the person picks and sets them and sends
no code, so a harmful firmware cannot be made through the server at all.

When a model writes code (an MCP for OWLOS, later), three barriers come first:

- **A closed box.** The build runs with no network, no secrets and limits on
  time, memory and size. A C file can pull any file it can read into the
  firmware or into the build's log (`#include`, `.incbin`), so the box holds
  nothing to take.
- **OWLOS's functions only.** The model's code is compiled on its own and may
  call only what OWLOS gives it: the device code, the renderer, the
  components. Raw WiFi frames (jammers, fake access points), a USB keyboard
  that types by itself, pins taken directly: refused before the firmware is
  linked.
- **A record.** Every build belongs to an account, with limits and a record of
  who built what: the server is no anonymous factory.

The model's code reaches the devices only through the firmware's device code,
which keeps the safe states of section 3, and a firmware a model made is
written to a board only after the person's Yes.

### 11.6 Web services as sources

A web service is a source like a sensor: planes (ADS-B), weather, ships, the
air. Its terms come with it, and each such source says:

- **where it is fetched**: on the controller, or on the server;
- **what may be kept**: its history, as a sensor's - or nothing;
- **whose it is**: the credit its terms ask for, drawn wherever its values
  show.

Some services allow personal, non-commercial use only: adsb.fi, for one, as
recorded in Flight Radar's skill `esp32-data-sources`, which lists each
service's terms. A controller that fetches for its own person is that use; a
shared server that fetches once and hands the data to many people is not. So
such a service is fetched by the controller, as Flight Radar does, and is kept
nowhere: its values go to the controller's screen and to that screen's twin in
its person's browser (11.3), and nowhere else. The server passes them on and
keeps none of them, not even the last; the panel's graphs, dashboards and value
pages do not offer them.

The platform keeps to this by itself: the store writes nothing for such a
source, the screen editor offers no graph of the day on it, and the element
that shows it draws its credit.

Then the radar's and the weather's HUDs are elements of a screen (11.4) on
these sources: connect a service, put its HUD on a screen, set it, build.

### 11.7 The order

- **Now**: the OWLOS of sections 1 to 10, its firmware built by the server from
  OWLOS's components with the screens laid out in the panel's screen editor
  (11.4), and a screen the controller draws itself, with its twin in the
  browser (11.2, 11.3); the firmware goes to the board over USB or over the
  air, signed, with rollback (11.4).
- **Laid in, not built**: web services as sources (11.6). The model has room
  for them from the start; the services come later.
- **Later**: a GitHub fork as a second way to build; code by a model over an
  MCP, after the barriers of 11.5.
