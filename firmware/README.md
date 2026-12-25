# The OWLOS firmware

One firmware for every board of the ESP32 family, built with ESP-IDF 5.5. It
holds every driver; what is wired to which pin comes from the panel, so a new
sensor on a board is an edit in the panel, not a new build
(../docs/ARCHITECTURE.md 3). It talks to the server over UDP
(../docs/PROTOCOL.md), and to the panel over the USB cable while it is being
set up (../docs/PROTOCOL.md 11).

```
BUILD.BAT                 for the ESP32
BUILD.BAT esp32s3         for another chip: esp32 esp32s2 esp32s3 esp32c3 esp32c6
BUILD.BAT all             for every chip, one after another
BUILD.BAT esp32 COM5      build, write it to the board on COM5, then show its log (Ctrl+] ends it)
```

## 1. Building

- **ESP-IDF 5.5** in `%USERPROFILE%\esp\v5.5\esp-idf` with its tools in
  `%USERPROFILE%\.espressif`, as Espressif's installer for Windows puts them
  (or `IDF_PATH` and `IDF_TOOLS_PATH` set to where they are). BUILD.BAT sets
  up the IDF's environment itself: any command prompt will do.
- **A folder a chip**: each chip builds in `build_<chip>` with its own
  `sdkconfig`, so building another chip rebuilds nothing. The settings come
  from `sdkconfig.defaults` (every chip) and `sdkconfig.defaults.<chip>` (that
  chip alone; only the S2 has one, section 4). A chip's `sdkconfig` is made
  from them once, and keeps what it was made with; so BUILD.BAT keeps the
  defaults it was made from (`defaults.used` in the build folder), and when a
  defaults file has changed since, it says so and makes the `sdkconfig` again.
- **Warnings stop it**: the IDF builds with `-Werror=all`, so a warning in
  these files is an error.
- **For the panel**: a build that comes right is copied to
  `server/web/firmware/<chip>/` with its `manifest.json`, by the server's
  `tools/FirmwarePack`; the panel writes it to a board from there. A build
  that fails leaves no `owlos.bin` behind, so nothing old is copied as new.
- **With its screens**: `set OWL_BUILT=<folder>`, a folder holding a
  `built_screens.h` that the server wrote for one controller
  (`GET /api/things/{id}/screens/build.h`, ../server/README.md 6), builds a
  firmware that draws those displays itself (../docs/PROTOCOL.md 8.1). It
  builds in `build_<chip>_built` and is not copied for the panel: it belongs
  to that controller alone. Without it, `main/built/built_screens.h` holds
  no screens, and none of the drawing's code or fonts is linked.
- **Built by the server** (../docs/ARCHITECTURE.md 11.4): the OWLOS server
  runs this same BUILD.BAT for a person's controller, with `OWL_BUILT` and
  `set OWL_BDIR=<folder>`, a build folder of its own (absolute) in place of
  `build_<chip>`, its `sdkconfig` in it. Beside `built_screens.h` it writes
  `built_id.h`, so the firmware says which build it is: `0.1.0+3fa2c1d09e8b`,
  OWLOS's version and the first signs of the build's key
  (`main/build_id.h`), in its HELLO and over USB. A firmware built by hand
  says `0.1.0`. Off Windows the server runs `build.sh`, which does what
  BUILD.BAT does with ESP-IDF's `export.sh`: written, but not run yet, for
  want of an ESP-IDF on Linux here.

## 2. Onto a board

- **From the panel**: a controller's **Set it up over USB** writes this
  firmware, then gives the board the WiFi and its setup line, all over the
  one cable (Chrome or Edge, on https or on localhost: Web Serial;
  ../docs/ARCHITECTURE.md 7).
- **From here**: `BUILD.BAT <chip> COMx` writes it with idf.py and shows the
  board's log.
- **The parts** go where the build's `flash_args` says, never at offsets typed
  by hand: the bootloader (0x1000 on the ESP32 and the S2, 0x0 on the others),
  the partition table at 0x8000, the OTA data at 0x19000, the firmware at
  0x20000. The flash's mode, speed and size in a board's header are kept.
- **Over the air**, from the controller's page, once the panel has given the
  board this server's signer over USB (section 6).
- **An ESP32-S2** is set up through a USB-serial chip on its TX and RX (43,
  44), the console it has: OWLOS has none on its own USB port (19, 20), and
  the panel stops and says so when the port it is given is that one.
- **4 MB of flash** at least (`partitions.csv`): NVS for the WiFi, the setup
  line, the signer and the wiring; two app slots of 1.9 MB - a firmware over
  the air goes into the one the board does not run, so a bad one is never the
  only one. Each chip's firmware takes about half a slot.

## 3. The code

```
main/
  main.c        the owl task: the link to the server, the wiring, the devices' rounds
  net.c         the WiFi and the UDP socket; finds the server by its name
  console.c     the USB console (../docs/PROTOCOL.md 11)
  store.c       NVS: the WiFi, the setup line, the signer, the wiring
  devices.c     the drivers: sensors, buttons, relays, LEDs, a buzzer, a servo; PWM, RMT, ADC
  sensors.c     DHT11/22, DS18B20, BME280/BMP280, SHT3x, BH1750, CCS811, HDC1080, ADS1015/1115
  i2c_bus.c     I2C on any two pins, set at run time
  screens.c     the displays: ILI9341, ILI9486, ST7789, ST7796, GC9A01 on SPI; SSD1306 on I2C
  built.c       the screens built in: their settings in NVS, each display's picture in strips
components/owl_proto/
                the protocol: packets and their seals, the link, the wiring, the values,
                frames and LZ4 - plain C with no ESP-IDF in it, the same on the PC
components/owl_gfx/, owl_screen/
                the renderer and its fonts (Cascadia, as OWLOS Air Quality UI draws it);
                the screens' tiles - the same C the server draws its pictures with
components/owl_built/
                a screen built in: its layout and settings read, each tile's value from the
                controller's own devices - plain C, the same on the PC
pc/             owl_proto on Windows: owltest (its checks, no server needed), owlpc
                (a controller with made-up devices, against a real server; --screen FILE:
                built with that screen; --signer TEXT --ota FILE: it takes a firmware over
                the air into FILE, --ota-back: and goes back from it) and owlpreview (the
                screens drawn into PNGs)
twin/           the panel's twin of a screen a controller draws itself: owl_built, owl_screen,
                owl_gfx and the node built to WebAssembly, into ../server/web/twin (twin/README.md)
```

- A device that does not answer (three readings in a row) shows `no_answer`
  in its `state`, and is started over; pins its chip cannot give it show
  `bad_pins`. An analog input reads on ADC1 only (ADC2 is the WiFi's).
- A CCS811 says `warming_up` for its first 20 minutes, and is told the
  temperature and humidity of another sensor once a minute: one on its own I2C
  bus if there is one (it sits by it), else any other of the wiring.
- An ADS1015 or ADS1115 is a device per input (`channel`): the Air Quality
  board's MQ135, MQ7 and photoresistor are three devices on one converter,
  each asking for its own conversion in turn.
- A relay starts in its `safe` state, and goes back to it when the server is
  gone - its session away for a minute, as long as the server takes to count
  it offline: a server that restarts, or a WiFi that drops for seconds,
  leaves the relays as they are. A display stays dark until its first
  picture, and one whose width or height is not one its panel has stays dark
  and shows `bad_size` (an SSD1306 16 to 128 by 16 to 64, a height of whole
  rows of 8; the others 16 to 480 each).
- The WiFi's IP puts a datagram back together from its fragments
  (`CONFIG_LWIP_IP4_REASSEMBLY`): one of the server's that a link on the way
  cut in parts still comes.
- A task that stops answering restarts the board (the task watchdog, 10 s).

## 4. Memory

The static memory as built, before the heap:

| Chip | Static RAM in use | Note |
|---|---|---|
| ESP32 | DRAM 43 %, IRAM 83 % | |
| ESP32, a screen built in | DRAM 51 %, IRAM 89 % | the fonts take 100 KB of flash: 47 % of its slot stays free |
| ESP32-C3 | DRAM 53 % | |
| ESP32-S2 | 91 % of the RAM it shares between code and data | the heap also gets the bootloader's RAM after start |

The S2 has 320 KB of SRAM for the code that runs from RAM and the data
together, so `sdkconfig.defaults.esp32s2` keeps the WiFi's code in flash; the
datagrams are small and the WiFi is fast enough without it. In these files
the static part is the node (its wiring and values, 17.7 KB), the link
(4.3 KB), one wiring being read (10 KB) and the devices' state (4.9 KB); the
wiring kept in NVS is read at boot into the heap, and the room goes back.
A screen built in (`OWL_BUILT`) keeps its picture's tiles and words in
static RAM (9.9 KB), and takes 22.5 KB of heap for one strip while it draws
(15 KB of work, 7.5 KB of pixels), given back after.

## 5. What is checked, and what is not

- Built for all five chips with ESP-IDF 5.5.
- A firmware over the air: owltest checks the SHA-256 and the signature with
  the PC's own crypto against what the server's .NET signs, the digest a
  firmware is signed as for one controller, and on the link one sent as the
  server sends it - kept where it is no older, refused as older, refused on
  another controller; the server's tests
  send one to the C# board over UDP (taken, gone back, refused), and the rig
  sends a server build to owlpc, which takes it whole, restarts into it and
  comes back with it (running), and with `--ota-back` comes back with the old
  one (went back). On the ESP32 the OTA and the trial are built, not yet run.
- `pc\BUILD.BAT` builds owl_proto on the PC and runs its checks; the server's
  rig (`server/tests/ServerRig`) runs owlpc against the whole server: HELLO
  to goodbye, values, wishes, a wiring, a display's frames.
- owltest also builds the panel's twin of a screen (`twin/`) on the PC: its
  picture is the controller's own, pixel for pixel, in colour and in one
  colour.
- The panel's USB setup was walked through in a browser against a made-up
  port: the board's answers, the WiFi, online, the errors.
- Built by the server (../server/README.md) in the panel demo, with ESP-IDF
  5.5 on Windows: a controller's first ESP32 build took 3:40 (all 1064
  steps), one after its screen changed 0:23 (its screens, main.c, console.c
  and the link), and the same inputs again came at once; the firmware holds
  the version that names its build. The write of a server build was walked
  through against a made-up port up to its Write button, and refuses a board
  set up as another controller. `build.sh` has not run yet.
- **Not yet run on a board.** The drivers, the displays, the WiFi, the USB
  console and the OTA were written to the parts' datasheets and the ESP-IDF API
  and built, but no board has run them yet: the first boards will show what the
  datasheets left out.

## 6. Over the air

A controller takes a new firmware from its server by a transfer
(../docs/PROTOCOL.md 12), and only one its server signed.

- **The signer**: whose firmware it takes - the first 16 bytes of the SHA-256
  of the server's firmware key, as 22 characters of base64url. The panel gives
  it over the USB cable as it sets the board up, and once it has written a
  build to it: `OWLOS SET {"signer":"..."}`. It is kept in NVS (`signer`),
  `OWLOS GET` says it, and `OWLOS FORGET` erases it with the rest. Nothing
  that comes over the network changes it. A board with no signer says zeros in
  its HELLO, and takes no firmware.
- **The transfer**: the START names the key and the signature; a key whose
  fingerprint is not the signer, or a firmware bigger than the slot, is refused
  there. The bytes go into the app slot the board does not run as they come
  (`esp_ota_write`), hashed on the way; nothing is held in RAM. At the DONE
  the signature must hold (ECDSA P-256, mbedTLS) over what it was signed as:
  "OWLOS firmware", this board's own id and the bytes' SHA-256, so a firmware
  signed for another controller is not taken. ESP-IDF must take the slot as
  an app for this chip, and the version in the app's header must be no older
  than the one the board runs (0.9.0 is older than 0.10.0; two builds of one
  OWLOS are neither): an older OWLOS goes to it over USB. Then the slot starts
  next, and the board restarts into it 2 s after its ACK.
- **On trial** (`CONFIG_BOOTLOADER_APP_ROLLBACK_ENABLE`): a new firmware
  starts as `ESP_OTA_IMG_PENDING_VERIFY` and says so in its log. Its first
  WELCOME makes it stay (`esp_ota_mark_app_valid_cancel_rollback`). If none
  comes in 5 minutes it marks itself bad and restarts, and the bootloader
  starts the slot it came from; any restart before the WELCOME - a crash, the
  power, the watchdog - goes back the same way. A firmware's START while on
  trial first makes the one it runs stay: ESP-IDF begins no new slot while
  the running one is still on trial.
- **The bootloader** checks the slots with the rollback on. Its size and the
  room it leaves free: ESP32 0x66d0 (8 %), ESP32-S2 0x5650 (23 %), ESP32-S3
  0x52c0 (35 %), ESP32-C3 0x52d0 (35 %), ESP32-C6 0x5860 (31 %). The ESP32's
  is the tightest: a bootloader option that grows it is measured first.
