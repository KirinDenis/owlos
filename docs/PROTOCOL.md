# The OWLOS board protocol, version 1

How an OWLOS controller and the OWLOS server talk: over UDP, in sealed
packets, by the rules below. The implementations are `server/Owlos.Protocol`
(C#) and `firmware/components/owl_proto` (C); a change here is a change in
both, and in the test vectors they share. Section 11 is the board's USB
console, which the panel speaks while it sets a board up:
`firmware/main/console.c` and the panel's `server/web/js/usb/`.

The protocol is built on ViewOwl's UDP frame delivery: the same 15-byte
header, the same windowed Go-Back-N transfer, the same palette+LZ4 frames.
Version 1 of OWLOS adds sealing, sessions with keys of their own, and the
messages of values.

## 1. Conventions

- Integers are little-endian. `u8 u16 u32 u64` unsigned, `i8 i16 i32` signed,
  `f32` an IEEE 754 single.
- `str8` is a string: a `u8` length, then that many bytes of UTF-8. No zero
  at the end.
- `id[16]` is a controller's id: its GUID's 16 bytes in the order of its text
  form (RFC 9562, big-endian), so `0193f1e2-...` starts with `01 93 f1 e2`.
- CRC32 is the standard one (zlib's, `esp_rom_crc32_le(0, ...)` on the ESP32):
  polynomial 0xEDB88320 reflected, start 0xFFFFFFFF, final xor 0xFFFFFFFF.
- The server listens on UDP port **8845**: the same number as its HTTP port,
  which is TCP.

## 2. The packet

```
offset size
     0    4  magic    0x534C574F - the bytes "OWLS" on the wire
     4    1  type     section 5
     5    2  session  0 before a session, then the server's number for it
     7    4  seq      the sender's number of this packet in the session
    11    2  length   bytes of the body
    13    2  flags    section 3
    15    n  body     a clear prefix (HELLO, WELCOME only), then the sealed part
  15+n   16  tag      AES-GCM tag - absent on a PLAIN packet
```

A packet is at most **1400 bytes**: a body of at most 1369 bytes. A packet whose
magic is wrong, whose length does not match the datagram, or whose tag does
not open is dropped without an answer.

## 3. Flags

| Bit | Name | Meaning |
|---|---|---|
| 0x0001 | LAST | The last DATA of a transfer. |
| 0x0002 | RETRY | This message was sent before and got no ACK; this is a new packet (a new seq) with the same message. |
| 0x0010 | BYE | The sender ends the session after this packet. |
| 0x0020 | RESTART | On CONFIG: restart once the ACK is sent. |
| 0x0040 | PLAIN | Not sealed: no tag. Only ERROR outside a session, and every packet on a partner's UART (section 9). |

## 4. Keys and sealing

A controller has a **secret** of 32 random bytes `K`. It is made when the
controller is added in the panel and shown once, in the setup line (section
10); the server keeps it sealed. Every key below comes from `K` with
HKDF-SHA256:

```
hello key  = HKDF(K, salt = board_nonce,                 info = "owlos v1 hello", 16 bytes)
link keys  = HKDF(K, salt = board_nonce || server_nonce, info = "owlos v1 link",  32 bytes)
             bytes 0..15: controller to server, bytes 16..31: server to controller
```

`board_nonce` (16 bytes) is random for every HELLO; `server_nonce` (16 bytes)
is random for every WELCOME. So every session has keys of its own.

A packet is sealed with **AES-128-GCM**:

- the key: the hello key for HELLO, else the link key of the sender's
  direction;
- the nonce (12 bytes): `seq` as `u32`, then 8 zero bytes;
- the associated data: the 15 header bytes, then the clear prefix if the type
  has one;
- the plaintext: the rest of the body; the 16-byte tag follows it.

Each direction numbers its packets from 1 (HELLO alone has seq 0, under its
own key); a number is never used twice in a session, a packet sent again gets
a new one. The receiver keeps the highest seq it has opened and a window of
the 64 before it, and drops a packet whose seq it has seen or that is older
than the window: a copied packet cannot be played again.

## 5. Messages

| Type | Name | From | Needs an ACK |
|---|---|---|---|
| 1 | HELLO | controller | answered by WELCOME |
| 2 | WELCOME | server | - |
| 4 | DATA | server | yes (acknowledged in order, section 7) |
| 5 | START | server | yes |
| 8 | ACK | both | - |
| 16 | DONE | server | yes |
| 32 | ERROR | server | - |
| 64 | PING | controller | yes |
| 65 | DECLARE | controller | yes |
| 66 | REPORT | controller | yes, and the ACK carries the open wishes |
| 67 | SET | server | yes |
| 68 | FORWARD | both | - (what it carries has its own) |
| 128 | CONFIG | server | yes |

### HELLO (1) - a controller starts a session

Session 0, seq 0. Clear prefix, 33 bytes:

```
u8      version      1
id[16]  controller   its id
u8[16]  board_nonce  random
```

Sealed with the hello key:

```
u32     boot      the controller's boot counter (kept in its flash, +1 at each start)
u32     hello     HELLOs sent since this boot: 1, 2, ...
str8    chip      "esp32", "esp32s2", "esp32s3", "esp32c3", "esp32c6"
str8    firmware  "0.1.0"
str8    board     a label of the board, may be empty
u8[6]   mac       the WiFi station MAC
u8      reset     why it last restarted: ESP-IDF's esp_reset_reason_t
u32     wiring    CRC32 of the wiring it runs; 0: none (a wiring with no devices is none too)
u32     declare   CRC32 of its values as last declared (section 6); 0: none
u16     mtu       the largest packet it takes, at most 1400
```

The server refuses a HELLO whose `(boot, hello)` is not greater than the last
one it accepted from this controller (ERROR 4): a copied HELLO cannot end a
live session.

### WELCOME (2) - the server opens the session

Session: the new session's number (never 0). Seq 1. Clear prefix, 16 bytes:
`u8[16] server_nonce`. Sealed with the server-to-controller link key:

```
u64     time     the server's clock: Unix milliseconds
u16     ping     seconds between PINGs
u16     report   seconds between REPORTs at most (sooner when a value changes)
u32     wiring   CRC32 of the wiring the server has for it (if not the controller's, a transfer follows)
u8      declare  1: DECLARE your values now; 0: the server knows them already
```

### ACK (8)

```
u32     acked    the seq of the packet acknowledged
...              more, by what it acknowledges:
```

| Acknowledged | More |
|---|---|
| REPORT | The open wishes, as SET's body (section 6); a count of 0 when there are none. |
| START | `u8 status`: 0 send it, 1 I have it already, 2 too big for me, 3 busy. |
| DATA | `u8 transfer`, `u16 next`: the chunk expected next; every one before it has come. |
| DONE | `u8 result`: 0 kept, 1 CRC mismatch, 2 could not use it. |
| any other | nothing |

### PING (64) - the controller is here

```
u32     uptime    seconds since boot
u32     heap      free heap, bytes
u32     heap_min  the least free heap since boot
i8      rssi      WiFi signal, dBm; 0: not on WiFi
u8      channel   WiFi channel; 0: none
u8[4]   ip        its own IPv4 address in its network, as a.b.c.d
str8    ssid      the WiFi network's name; empty: none
u8[6]   bssid     the access point's MAC; zeros: none
i16     temp      the chip's temperature, tenths of a degree C; -32768: none
u8      frames    how many displays follow, each:
  u8    device      the display's place in the wiring's list of devices, from 0
  u32   crc         CRC32 of the frame it shows; 0: none yet
```

The server keeps these as the values of the built-in device `sys`:
`sys.rssi` (dBm), `sys.heap` and `sys.heap_min` (B), `sys.uptime` (s),
`sys.temp` (C).

### DECLARE (65) - the controller's values

```
u8      part      0, 1, ...
u8      parts     how many parts in all
u8      count     entries in this part:
  str8  device      "dht1", "relay1"
  str8  name        "temperature", "on", "state"
  u8    type        0 text, 1 int, 2 float, 3 bool
  u8    access      0 read, 1 write
  str8  unit        "C", "%", "" ...
```

The entries are numbered from 0 across the parts, in order: at most 128
values. The CRC32 of a declaration is the CRC32 of all its entries' bytes,
part after part. A controller declares after a WELCOME that asks it, and
again whenever its values change (a device added, a driver started); it does
not report before its declaration is acknowledged.

Every device of the wiring has a value `state` (text): `ok`, `starting`,
`no_answer` (the sensor does not answer), `bad_pins`, `unknown_driver`.

A colour (the `color` of a WS2812) is text: `#` and six hex digits, red,
green, blue (`#ff8800`); the panel sends it in small letters.

### REPORT (66) - values now

```
u8      count     entries:
  u8    number      the value's number from the declaration
  ...   value       by its declared type: text str8, int i32, float f32, bool u8 (0, 1)
```

A report may hold any of the values: the ones that changed, or all of them.
The ACK carries the open wishes.

### SET (67) - wishes

The same body as REPORT, from the server: the values a person wants. The
controller carries them out and reports the result.

### CONFIG (128)

```
u16     ping     seconds between PINGs; 0: keep
u16     report   seconds between REPORTs; 0: keep
```

With RESTART, the controller restarts once it has sent the ACK.

### START (5), DATA (4), DONE (16) - a transfer

```
START:  u8 transfer   its number, 1..255, then 1 again
        u8 kind       1 wiring, 2 frame
        u8 device     for a frame: the display's place in the wiring, as in PING; else 0
        u32 size      bytes in all
        u32 crc       CRC32 of all the bytes
        u16 chunk     bytes per DATA
        u16 chunks    how many DATA

DATA:   u8 transfer
        u16 index     0 .. chunks-1; LAST on the last one
        ...           the bytes

DONE:   u8 transfer
```

### ERROR (32)

```
u8      code
str8    text     a short word for a person; may be empty
```

Outside a session an ERROR is PLAIN (session 0, no tag), and never larger
than the packet it answers.

| Code | Meaning | The controller then |
|---|---|---|
| 1 | No controller with that id. | Shows "not known to the server" and tries again in minutes. |
| 2 | The seal does not open: a wrong secret. | Shows "wrong key: set the new setup line". |
| 3 | Refused: the owner's account is blocked or gone. | Tries again in an hour. |
| 4 | An old HELLO. | Counts `hello` on and says HELLO again. |
| 5 | The server is busy. | Tries again in a minute. |
| 6 | That version is not spoken. | Shows it; needs a new firmware. |
| 7 | A transfer failed (in a session). | Nothing: the server starts it again. |
| 8 | No such session (after the server restarted, say). | Says HELLO at once. |

### FORWARD (68) - a child's packet through its gateway

```
u8      link      1 ESP-NOW, 2 UART
u8[6]   address   the child's MAC; zeros on a UART
...               the child's packet as it is: header, body, tag
```

Sealed in the gateway's session; neither side acknowledges a FORWARD itself.
The child seals its own packets with its own keys: the gateway carries them,
it cannot read or change them. The server answers a child inside a FORWARD
to the child's gateway.

## 6. The wiring's bytes

What a transfer of kind 1 carries:

```
u8      version   1
u8      count     devices:
  str8  id          "dht1"
  str8  driver      "dht", "relay", "ili9486"... (catalog/drivers.json)
  u8    place       0 the controller's own pins, 1 the partner's
  u8    pins        then that many:
    str8  role        "data", "sda", "scl", "cs", "dc"...
    u8    gpio
  u8    options     then that many:
    str8  key         "model", "interval", "invert"...
    i32   value
```

The CRC32 of these bytes is the wiring's CRC, in HELLO and WELCOME, with one
exception on both sides: a wiring with no devices is none, CRC 0. The
controller keeps the wiring in its flash and runs it; it keeps the old one if
the new one does not come whole.

## 7. Delivery

- A message that needs an ACK is sent again when no ACK comes: after 500 ms,
  1 s and 2 s - four sends in all, each a new packet with RETRY. The ACK names
  the seq of the send it answers; the sender takes an ACK of any of its sends.
- Each side has at most one such message in flight (the controller its
  DECLARE, REPORT, PING in turn; the server its CONFIG, SET, START, DONE in
  turn), and besides it the DATA of one transfer.
- DATA goes Go-Back-N, as in ViewOwl: up to 8 chunks in flight; the receiver
  keeps only the chunk it expects next, and acknowledges every DATA with the
  number of the chunk it expects; a chunk with no ACK in 500 ms is sent again
  from there, 3 times at most, then the transfer ends with ERROR 7.
- Every message can be handled twice with no harm: the same SET twice sets
  the same value; the same REPORT twice keeps the same values.
- The server forgets a session after 60 s without a packet that opens. The
  controller says HELLO again when a PING gets no ACK in four sends, or on
  ERROR 8.

The defaults: PING every 20 s (it keeps the way through a home router open,
so the server can send a wish at once), REPORT every 10 s and when a value
changes, at most once a second.

## 8. Frames

What a transfer of kind 2 carries is a ViewOwl frame, unchanged:

```
0x03  palette + LZ4 (the default)
      u8 flag (0x03), u8 colours (1..255), the palette (colours x 2 bytes),
      u16 blocks, then each block: u16 size (bit 15: stored as it is; bits 14..0: its bytes), its bytes.
      Each block is up to 4096 palette indices, LZ4-compressed (the raw LZ4 block format).
0x00  raw: u8 flag (0x00), then every pixel.
```

A pixel is 16-bit colour, 5-6-5, high byte first. The frame's CRC32 is in
START and in the controller's PING: the server sends a frame only when it
differs from the one shown.

The frame is the display as it stands: the width and height of its wiring's
options (else its driver's size), after its rotation. The controller turns
its panel so and fills it from the top left corner, row by row.

- **One colour** (an OLED): the server sends only 0x0000 and 0xFFFF - a pixel
  is lit when it is not 0. (It cuts every colour at half its brightness:
  3R + 6G + B of the 8-bit values at least 1280.)
- **A round display**: a square frame; what lies outside the circle is the
  background, never seen.
- **When**: only while the controller runs the wiring the server has for it
  (the same CRC, section 6), one transfer at a time, a new wiring before any
  frame.
- **A refusal holds**: START's 2 (too big) and DONE's 2 (could not use it)
  end that picture - the server sends that display nothing more until it has
  drawn a different one. A frame that fails otherwise (a CRC mismatch, a
  transfer that stalls) is tried three times in all.
- **Drawn as it comes**: a controller need not hold a frame. It may draw each
  block as it opens, in order; the CRC is checked at DONE, and a frame that
  failed is drawn again whole by the next try.

## 9. A partner on a UART

A partner (an Arduino beside the controller) speaks the same packets on the
wire, PLAIN: the wire is inside the person's own device. Each packet goes as
COBS of (packet, CRC-16/CCITT-FALSE of the packet), then a 0x00; 115200 baud,
8N1. The controller is the server for its partner: the partner says HELLO,
the controller sends it the partner's part of the wiring, the partner
DECLAREs and REPORTs its devices, the controller SETs them. Over the network
the partner's devices are the controller's own.

## 10. The setup line

What a controller needs to find and open the server, in one line the panel
shows once:

```
owl1 <host> <port> <id: 32 hex digits> <secret: 43 characters of base64url>
```

The same secret, as text, is also the bearer token of the HTTP report
(`POST /api/thing/report`).

## 11. The USB console

While a board is being set up, the panel talks to it over the USB cable
(Web Serial, 115200 baud, 8N1): lines of text, each ended by `\n`, on UART0
(a board's USB chip, a CH340 or a CP210x) and on the chip's own USB where it
has one (USB Serial/JTAG). The board's log shares the wire, so a page sends
`\n` before each line it sends, and looks for `OWLOS ` anywhere in a line it
reads. A line is up to 1023 bytes.

| The page sends | The board answers |
|---|---|
| `OWLOS HELLO` | `OWLOS READY owlos <version> <chip> <mac>` - once at power on too |
| `OWLOS GET` | `OWLOS CFG {...}`, below |
| `OWLOS SET {"ssid":"..","pass":"..","line":"owl1 .."}` | `OWLOS OK`, or `OWLOS ERR <why>` |
| `OWLOS FORGET` | `OWLOS OK`; then it erases the WiFi, the setup line and the wiring, and restarts |
| `OWLOS RESTART` | `OWLOS OK`, then it restarts |

- **READY**: `<chip>` is the catalog's id of the chip (`esp32`, `esp32s3`,
  ...), `<mac>` its WiFi MAC as 12 hex digits, lower case. A board on the
  chip's own USB comes back as another port after a restart: the page finds
  it again by this MAC.
- **SET** takes any of the three: the WiFi's name (up to 32 bytes) with its
  password (up to 64, none for an open network), the setup line (section
  10), or both; each is kept in NVS and used at once. The JSON is checked
  whole before anything is kept. The board wipes the line once read and never
  says the password or the secret back.
- **CFG** is one JSON object: `firmware` (`owlos`), `version`, `chip`,
  `mac`, `ssid`; `wifi` - `no_wifi`, `joining`, `connected`, `wrong_password`
  or `not_found`; `ip`; `setup` (a setup line is kept); `server` and `port`
  (the line's), `id` (the controller's id); `stage` - `off`, `hello`, `online`
  or `wait`; `error` (the server's last ERROR code, section 5, 0 for none);
  `devices` (how many it runs).
- **ERR** says why in words for a person: the settings do not read, nothing
  to set, the WiFi has no name, the setup line does not read, the board could
  not keep it, a line too long, no such command.
