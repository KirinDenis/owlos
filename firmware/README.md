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
  chip alone; only the S2 has one, section 4). A chip's `sdkconfig` keeps what
  it was made with: after changing a defaults file, delete
  `build_<chip>\sdkconfig` and the next build makes it again.
- **Warnings stop it**: the IDF builds with `-Werror=all`, so a warning in
  these files is an error.
- **For the panel**: a build that comes right is copied to
  `server/web/firmware/<chip>/` with its `manifest.json`, by the server's
  `tools/FirmwarePack`; the panel writes it to a board from there. A build
  that fails leaves no `owlos.bin` behind, so nothing old is copied as new.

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
- **4 MB of flash** at least (`partitions.csv`): NVS for the WiFi, the setup
  line and the wiring; two app slots of 1.9 MB, so a firmware can later come
  over the network and a bad one is never the only one. Each chip's firmware
  takes about half a slot.

## 3. The code

```
main/
  main.c        the owl task: the link to the server, the wiring, the devices' rounds
  net.c         the WiFi and the UDP socket; finds the server by its name
  console.c     the USB console (../docs/PROTOCOL.md 11)
  store.c       NVS: the WiFi, the setup line, the wiring
  devices.c     the drivers: sensors, buttons, relays, LEDs, a buzzer, a servo; PWM, RMT, ADC
  sensors.c     DHT11/22, DS18B20, BME280/BMP280, SHT3x, BH1750
  i2c_bus.c     I2C on any two pins, set at run time
  screens.c     the displays: ILI9341, ILI9486, ST7789, GC9A01 on SPI; SSD1306 on I2C
components/owl_proto/
                the protocol: packets and their seals, the link, the wiring, the values,
                frames and LZ4 - plain C with no ESP-IDF in it, the same on the PC
pc/             owl_proto on Windows: owltest (its checks, no server needed) and owlpc
                (a controller with made-up devices, against a real server)
```

- A device that does not answer (three readings in a row) shows `no_answer`
  in its `state`, and is started over; pins its chip cannot give it show
  `bad_pins`. An analog input reads on ADC1 only (ADC2 is the WiFi's).
- A relay starts in its `safe` state, and goes back to it when the server is
  gone; a display stays dark until its first picture.
- A task that stops answering restarts the board (the task watchdog, 10 s).

## 4. Memory

The static memory as built, before the heap:

| Chip | Static RAM in use | Note |
|---|---|---|
| ESP32 | DRAM 42 %, IRAM 83 % | |
| ESP32-C3 | DRAM 53 % | |
| ESP32-S2 | 90 % of the RAM it shares between code and data | the heap also gets the bootloader's RAM after start |

The S2 has 320 KB of SRAM for the code that runs from RAM and the data
together, so `sdkconfig.defaults.esp32s2` keeps the WiFi's code in flash; the
datagrams are small and the WiFi is fast enough without it. In these files
the static part is the node (its wiring and values, 17.7 KB), the link
(4.3 KB), one wiring being read (10 KB) and the devices' state (4.9 KB); the
wiring kept in NVS is read at boot into the heap, and the room goes back.

## 5. What is checked, and what is not

- Built for all five chips with ESP-IDF 5.5.
- `pc\BUILD.BAT` builds owl_proto on the PC and runs its checks; the server's
  rig (`server/tests/ServerRig`) runs owlpc against the whole server: HELLO
  to goodbye, values, wishes, a wiring, a display's frames.
- The panel's USB setup was walked through in a browser against a made-up
  port: the board's answers, the WiFi, online, the errors.
- **Not yet run on a board.** The drivers, the displays, the WiFi and the
  USB console were written to the parts' datasheets and the ESP-IDF API and
  built, but no board has run them yet: the first boards will show what the
  datasheets left out.
