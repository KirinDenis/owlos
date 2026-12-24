# Waveshare ESP32-S3-Touch-LCD-7 (build `wave7`)

Waveshare's 7" 800x480 on the S3's RGB bus, GT911 touch, an I2C IO expander for the panel's reset and supply, the
backlight and the touch's reset. Driven by chipguyhere's library with the moving layer over the frame.

- Build: `wave7`, `RADAR_DISPLAY` 15 (`DISPLAY_WAVE7_800x480`), target esp32s3. `RADAR_OVERLAY` 1. Also in build.sh
  (macOS and Linux). Released in 0.14.
- How sure: brought in by chipguyhere from the fork chipguyhere/OWLOS-FLIGHT-RADAR-7-7B and run on one there (README;
  FORK-NOTES.md item 6, 2026-11-11). board.h's line "the -7 not yet" is older than that. Run here since 2026-12-17
  (a -7, the 0.18.5 beta, see "Run here" below). Experimental on the site.
- Sister board: [wave7b](wave7b.md), the same library, another build.

## Chip, flash, PSRAM, USB

ESP32-S3-WROOM-1 N8R8 ([esp32-s3](../chips/esp32-s3.md)): 8 MB flash, 8 MB octal PSRAM. The -7 run here (bought
2026-12) has 16 MB flash: esptool read ESP32-S3 (QFN56) rev v0.2, 8 MB embedded PSRAM, 16 MB flash [measured]. The
8 MB table runs on it as it is. The partition table keeps the
4 MB layout's app and tiles and adds a core dump on flash at 0x400000 (`partitions_wave7.csv`): the board often runs
with nobody on its serial port, and `idf.py coredump-info` reads a crash afterwards.

## Screen

800x480 on the RGB bus, the 5" boards' layout at 3/2 (534x320). The panel, its pins and timing, and the expander belong
to chipguyhere's 7/7B library, vendored in `components/chipguy_lcd7_7b` (MIT) with a small Arduino shim (`Arduino.h`,
`Wire.h` as TwoWire over the firmware's own `i2c_master` bus, which the GT911 shares). The panel is fed from PSRAM through
two bounce buffers (10 rows, not the library's 20, for internal RAM) by the library's fill task, and the moving layer
(the planes, the sweep, the compass ring) is put over each chunk as it lands. Design and numbers: FORK-NOTES.md and
the README's "The moving layer"; bus: ../../../esp32-lcd-touch/references/bus-rgb.md.

The library detects the board at run time, but the layout is fixed at build time, so each board has its own build.
Flashing the wrong one leaves the screen dark and the log names the right one.

## Touch

GT911 on I2C SDA 8, SCL 9, shared with the expander and the I2C header. Its reset goes through the expander:
lcd_wave7.c does it before `tp_init`. ../../../esp32-lcd-touch/references/touch/gt911.md.

## Buttons

BOOT is GPIO 0, a panel data line: no button the firmware can read (`PIN_BUTTON -1`, the site's `noboot`).

## Backlight, and the owners' GPIO 6 mod (since the 0.17 beta, run by the mod's owner)

Stock, the -7's light only turns on and off: EXIO2 on the CH422G, which is the panel's DISP line too. Asked in issue #15
(2026-11-24) by an owner who had done the mod. Two mods are about, wired differently:

- The issue's, the one the firmware follows [measured by the owner on the 0.17 beta, 2026-11-29]: a wire from GPIO 6,
  the J8 connector's sensor pin, to a test point on the feedback of the AP3032 backlight driver; nothing taken off, no
  parts added. The easy way: the 3-pin cable from Waveshare's box, its 3V3 and GND wires taken out of the connector,
  the sensor wire soldered to the test point. EXIO2 is only a static enable, left on: an unmodded board stays at full
  light. The duty is the light: more duty, brighter. At 5 kHz the coil sang while dimmed; it also hums a little at
  full light without any PWM, the step-up's own.
- The community's (Home Assistant forum thread "ESP32-S3 7inch Capacitive Touch Display Adjust brightness", openHASP
  discussion #602) [docs]: the driver (MP3302 there) cut off the DISP line by removing a resistor and a capacitor, and
  the wire from GPIO 6 to its enable; 1 kHz, high is lit. Others wired GPIO 16 (the RS-485 test point) the same way.
  Waveshare's -7B dims at 1 kHz.

How the beta got there, three builds in one day: the first had the community's mod in mind (high lit, 1 kHz) while
the issue's owner had already written "inverted"; the second followed those words (0% duty the brightest, 5 kHz, the
light 20 + 0.8 p); on the board it was backwards, the owner had read "inverted" in other code, not off his own board.
Lessons: read the asker's last answer before building on what others did; a polarity someone read is not one they
measured, so ask "did you see it on your board?" before building; the light in SET's steps is what the owner wants,
not a floor of the firmware's own; keep a PWM near a coil above 20 kHz.

The third build (25 kHz, not inverted) was announced in the issue before it was pushed: the owner pressed FLASH AGAIN
the same day, got the second build again from the site, and reported "as before, still inverted" (2026-11-30). It
went up as build 67 (4a45f49) on 2026-12-01. A reply that says a build is on the site is posted after the site shows
it (fw/versions.json's beta text names the build and commit), and names the build, with a log line the owner can
check it by: here "the light dims by PWM on GPIO 6 (the backlight mod), 25000 Hz", the second build's said 5000 Hz.

In the firmware (`RADAR_BL_GPIO6`, the `wave7` build only): SET, VIEW, DIMMING (`bl_pwm`, NVS key `blpwm`, off until
set), lcd_wave7.c `disp_bl_pwm`: LEDC timer 0 channel 0, 10 bits, 25 kHz on GPIO 6, the duty 1024 p / 100 (1024 holds
it high, IDF 5.5 takes 2^bits as full); the channel starts at that duty, not 0, so turning it on does not flash dark.
Turned off, `ledc_stop` and `gpio_reset_pin`. Off by default because without the mod GPIO 6 is a sensor's input on
J8, and driving it would fight a sensor there.

Build 67 on the board [measured by the owner, 2026-12-01]: the right way round, the coil quiet at 25 kHz. 100% and 50%
look nearly the same, 25% is the first step seen as darker, 10% clearly so but still too bright for a dark room at
night, so 0.17 added 5% and 1% to every board's BACKLIGHT and NIGHT (core/ui.h `UI_BACKLIGHTS`, new steps only at
the end so a kept step stays the same light). The whole board draws about 2.7 W at 100% and 1.9 W at 10%. The owner
also asked for a free setting from 0 to 100%, a slider; left for later.

The next build on the board [measured by the owner, 2026-12-01]: 5% is good, at 1% the light goes out (the AP3032
stops; the duty is 10 of 1024 there), so the lowest step became 2% at the owner's word. Build 70 (83cc35d): 2% (20 of
1024) dark as well. So the floor went into this board's driver, not the shared steps: lcd_wave7.c `BL_LOWEST` 5, a
step under it lights as 5% (0 stays off, the expander's), and the other boards keep 2%; the PWM's log line ends
"25000 Hz, not under 5%", the owner's way to tell the build. Lessons: the lowest step of a
dimmer is measured on the board, not picked by the eye's halving, nor guessed again a step at a time (each guess is
an owner's flash and a day); a floor that is one driver's goes in that board's driver, not in the steps every board
shares.

## board.h

```c
#elif RADAR_DISPLAY == DISPLAY_WAVE7_800x480 || RADAR_DISPLAY == DISPLAY_WAVE7B_1024x600
/* Waveshare ESP32-S3-Touch-LCD-7 (800x480, ESP32-S3-WROOM-1 N8R8) and -7B (1024x600, N16R8). added by
 * chipguyhere, driven by chipguyhere's 7/7B library, vendored in components/chipguy_lcd7_7b, which owns
 * the panel, its pins and timing, and the board's I2C expander (panel reset and supply, backlight,
 * the GT911's reset). lcd_wave7.c. the panel is fed from the PSRAM through two bounce buffers by
 * the library's fill task, and the moving layer (ovl.c) is put over each chunk as it lands.
 * one library for both boards, but the layout is built for one glass: each has its own build, and
 * the wrong one says so in the log. a -7B ran it here (2026-11-11); the -7 not yet */
#define DISP_WAVE7     1
#define DISP_STRIP     4        // rows a strip of the background, drawn on the second core (main.c bg_task): 16 KB of RAM
#define TOUCH_GT911    1        // its reset goes through the expander: lcd_wave7.c does it before tp_init
#define PIN_I2C_SDA    8        // the expander, the touch, the I2C header
#define PIN_I2C_SCL    9
#define PIN_BUTTON   (-1)       // BOOT is GPIO0, a panel data line
```

## sdkconfig and partitions

`sdkconfig.defaults` + `.esp32s3` + `.s3lcd` + `.s3rgb` + `.layer` + `.wave7` (copy in ../board-files.md, from before
2026-11-29, when `.wave7` held both: since then the memory part is `.layer`, which the 5" CrowPanels take too, and
`.wave7` keeps the 8 MB flash, the partition table and the core dump). What the two add:
run-time stats (the library reads each core's idle share from them); plain malloc of 1 KB or more may go to PSRAM;
big static state in PSRAM (about 65 KB of internal RAM back); software AES (the hardware AES failed with TLS buffers in
PSRAM); 8 MB flash, `partitions_wave7.csv`, a core dump on flash; the task watchdog does not watch core 0's idle task
(a TLS handshake beside a page being drawn left it no turn, which is no hang). App about 1.34 MB (built).

A build folder made before `sdkconfig.defaults.wave7` existed kept the old settings and hung on a dark screen after
the WiFi started; lcd_wave7.c now refuses to build with them (`#error` on the old values).

## Run here (2026-12-17, a -7, the 0.18.5 beta)

- The serial port is the UART one (CH343). The board has a UART selection switch, UART1 / UART2: at UART2 nothing
  answered on the port, not a quiet listen, not an RTS pulse, not BOOT and RESET by hand. At UART1 it answers and the
  auto-download works (DTR/RTS reset, no buttons) [measured]. Another program's monitor on the port (an esp-idf
  monitor in VS Code) also looks like a dead board: ask first.
- A whole-flash backup first: 16 MB, the factory demo kept.
- Pieces of rows in the wrong place, coming and going [measured]: a bar across a letter, a second dot over a full stop,
  dashes under words; still for seconds, changing when another screen opened, gone after a while. The core's
  picture was clean: the PC preview of the same desk drawn whole and in the board's 16-row strips, diffed, differed by
  a few grid dots, not by these. The panel's feed: the two bounce buffers' turn went wrong after one fill late by
  1.1 ms in the first 10 s, and stayed wrong, every fill then went into the buffer going out (16705 of 16705 in 10 s).
  Fixed by the library's own detection (`LCD7_7B_BOUNCE_DESYNC_WORKAROUND=1` in the component's CMakeLists, off in
  the library's build): it fills the other buffer, the picture clean, the log's desyncs count them. Before, that log
  said "desyncs 0" because nothing counted them. The 7B and the 5" CrowPanels with the moving layer take the same
  library: built, not run. ../../../esp32-runtime/references/traps.md, "Pieces of rows".
- A restart when an app opened from the desktop (LoadProhibited at 0x1480, the desktop's drawing on the second core)
  [measured]: the background task draws from a copy of a frame before and takes ~300 ms; the ui freed the desktop's
  picture under it. On the boards whose second core draws the background on its own the picture is kept now. 160 apps
  opened and closed at uneven gaps over the console's `OWLOS APP`: no restart.
- On WiFi (2026-12-18), the same fault going back to the desktop: the radar disc's table of angles freed under
  the second core (`disc_pass`), 2 restarts in 120 apps opened; kept on these boards now, 200 apps, no restart.
  A crash shows on the panel as stripes from the buffers left standing, then the restart. On WiFi the radar
  19 fps, 22 ms a frame with 12 planes; internal RAM 68 KB free, 33 KB at the least (WiFi takes its share; 69 KB
  at the least in DEMO).
- Opening the port can restart the board [measured]: a port opened the way Chrome's Web Serial does it (DTR and
  RTS on) after one that left both off (esptool, a monitor) resets it through the auto-reset circuit, every time;
  the other way round too. The CH343 driver seems to raise the lines one after the other. The board answers
  READY some 5.5 s after.
- With both: the desk 330 ms a frame (3 fps, it is mostly still), the radar 16 to 19 fps, 25 to 31 ms; PSRAM heap
  2.07 MB on the desk, 1.96 MB on the radar; internal RAM 74 KB free, 31 KB in one piece, 69 KB at the least. Panel
  34.1 Hz at 14 MHz, no fill dropped, no layer row late.
- A night with both (11 hours, the radar in DEMO, no WiFi set yet, 12 made-up planes) [measured]: no restart;
  19 fps, 25 ms a frame; PSRAM
  heap 1.96 MB, internal RAM 74 KB free and 69 KB at the least, the same as in the first minutes; 3 layer rows late
  in all, no fill dropped.

## Measured (by chipguyhere, on the fork's board)

The -7 runs (2026-11-11): 22 to 23 fps on the demo sky, no late rows, 2.4 MB of PSRAM heap free. The README gives about
34 frames a second for the sweep on the 7.

## Sources

chipguyhere's 7/7B library and the fork; FORK-NOTES.md in OWLOS Flight Radar.
