# One renderer, three targets

The same C draws a picture on an ESP32 board's screen, into PNG files on a PC and in a web page. Two scenes show it:
a basic one (boxes, lines, rings, text and a turning cube) and an aquarium (fish that school, turn and come to a tap,
plants that sway in layers, bubbles, food, light from the lid).

![The aquarium at 320x240](pictures/aquarium-after-a-tap.png)

This is how the OWLOS firmwares are made: a screen is drawn and looked at on the PC first, a person tries it in the
browser, and only then it goes to a board. It saves the slow part of the work, flashing and looking at a small glass,
for the end. The renderer here is cut from OWLOS Flight Radar's `core/gfx.c`.

The skills that explain it: [esp32-ui-drawing](../../esp32-ui-drawing/SKILL.md), its
[living-scenes.md](../../esp32-ui-drawing/references/living-scenes.md) for the aquarium and
[pc-preview-tool.md](../../esp32-ui-drawing/references/pc-preview-tool.md) for the PC and the page.

## What is in here

```
core/        no hardware: the renderer (gfx), the 3x5 font (micro), the scene contract (scene.h)
basics/      the first scene: boxes, lines, rings, discs, light, text, a cube
aquarium/    the second scene: tank.c moves the world, tank_draw.c draws it
desktop/     the PC: a session of time and taps, every shot a PNG, the strips checked
web/         the page: the scene built to WebAssembly, the pointer is the finger
esp32/       the board: ESP-IDF project for the 2.8" and 3.5" CYDs and the round 1.28" ESP32-C3
pictures/    a few shots for this page
```

No file is copied between the targets. The desktop, the page and the board each build `core/` and one scene folder as
they are.

## The scene contract

A scene gives four functions and knows nothing else (`core/scene.h`):

- `scene_init()` once.
- `scene_frame(now_ms)` once a frame: the world moves on to `now`, and everything the strips need is worked out
  (positions, shapes, colours, the order of the fish).
- `scene_strip(cv)` many times a frame, one strip of rows at a time: it only reads what `scene_frame` left, and draws.
- `scene_touch(x, y, down)` a finger, in screen pixels.

Why strips: a 320x240 frame in RGB565 is 150 KB, more than a classic ESP32 without PSRAM can hold for it. The scene is
drawn again for each strip of 24 rows into a small 32-bit buffer, dithered to 565 and sent by DMA while the next strip
is drawn. Because a strip only reads, the two cores of an ESP32 can draw two halves of one strip at the same time, and
the PC can draw the frame in one go and compare.

The world moves in fixed 10 ms steps and all chance comes from one seeded generator, so the same `now` gives the same
picture on every target. That is what makes the PC a test.

## The PC

Windows with Visual Studio 2022 (C++), or Linux and macOS with any C compiler:

```
desktop\BUILD.BAT                    the aquarium at 320x240, shots in desktop\shots\aquarium
desktop\BUILD.BAT basics             the first scene
desktop\BUILD.BAT aquarium 480 320   another screen size
desktop\BUILD.BAT aquarium round     the round 240x240 glass
desktop\BUILD.BAT aquarium 320 240 film   300 frames for a film as well
./desktop/build.sh aquarium          the same on Linux and macOS
```

The session runs 30 seconds of the scene with two taps and writes seven shots. Each shot is drawn three ways: in
24-row strips as the CYD draws it, in 12-row halves as its two cores draw them, and as one strip of the whole screen.
The three must be the same pixel for pixel. A line `strips SAME` per shot says they are; a difference prints the first
row and the run fails.

## The web page

Emscripten, then any static web server (a page opened as a file cannot load WebAssembly):

```
web\BUILD.BAT              basics.js and aquarium.js at 320x240, in web\
npx http-server web        then open http://localhost:8080
```

`?scene=basics` or `?scene=aquarium` picks the scene. Click or tap the picture: it is the board's touch screen. The
line under it says the frames a second and how long the C takes for a frame.

## The board

ESP-IDF 5.5:

```
esp32\BUILD.BAT                          the aquarium for the 2.8" CYD (ESP32-2432S028R)
esp32\BUILD.BAT cyd35                    the aquarium for the 3.5" CYD (ESP32-3248S035R, 480x320)
esp32\BUILD.BAT round                    the aquarium for the round 1.28" CrowPanel (ESP32-C3)
esp32\BUILD.BAT cyd28 basics             the first scene
esp32\BUILD.BAT cyd28 aquarium COM5      built, flashed to COM5, its log shown
./esp32/build.sh round aquarium /dev/ttyUSB0   the same on Linux and macOS
```

The boards are two kinds of chip: the CYDs' ESP32 has two cores with a floating point unit, the round board's C3 has
one RISC-V core without one (`core/gfx.h` takes whole numbers in its busiest loops there). On the 3.5" CYD the touch
chip sits on the screen's own SPI bus, so it is asked only while no strip is going out.

What the board does:

- The first start asks for the touch alignment: the scene goes on behind a dark veil and five crosses come one by one.
  Touch and hold each. The CYD's resistive panel needs it; on the round board it finds out how the touch chip's axes
  lie. Holding BOOT for 2 seconds asks for it again.

  ![The first start](pictures/first-start-alignment.png)

- The 2.8" CYD is sold in three revisions with three different screens and the same name. A board that shows wrong
  colours or stands on its head: press BOOT, it starts the screen the next way. The board keeps what was picked.
- The touch is read after every strip and handed to the scene between frames, so a quick tap is not lost.
- Every 5 seconds the log says the frames a second, the time of the world and of the strips, and strips that waited.

![The round board's glass](pictures/aquarium-round.png)

## How sure this is

- Measured on the PC: every session of both scenes at 320x240, 480x320, 240x240 and round gives `strips SAME`. The web
  build gives the same pixels as the PC build (both scenes at 3000 ms, every channel of every pixel). The alignment's
  fit, fed presses through a known map with noise, lands within 1.4 px everywhere and refuses a press 60 px off.
- Built: the aquarium for all three boards and the basics for the 2.8" and the round one, with ESP-IDF 5.5, no
  warnings.
- Measured on the boards, the aquarium, each for over five minutes with taps:
  - the 2.8" CYD (ILI9341 at 40 MHz, 24-row strips): 15.0 to 15.6 frames a second, the world 6 ms a frame, the strips
    56 to 59 ms, no strip late, 202756 bytes free after the start;
  - the 3.5" CYD (ST7796 at 40 MHz, 20-row strips): 9.2 to 9.6 frames a second, the world 8 to 9 ms, the strips 94 to
    99 ms, no strip late, 184800 bytes free after the start.

  The wire alone needs about 31 ms for 320x240 and 61 ms for 480x320 at 40 MHz, so on both the drawing, not the
  sending, sets the pace. The touch alignment and taps worked on both.
- Found on the boards, not on the PC: the waves took their angles as seconds since the start times a speed, and past
  about 201 rad the boards' `sinf` takes a far slower path. The world's time grew with the uptime, from 5 to 40 ms on
  the 2.8" in four and a half minutes. Now every slow movement takes its angle from `now % period`
  (`aquarium/tank.c`, `phase_at`), and the world's time stays flat.
- Not run yet on the round board. Its pins, screen start-up and touch code are Flight Radar's, where they run.

## The basic scene

![Basics](pictures/basics-320x240.png)

Each thing in it shows one call: boxes mixed by alpha (`gfx_fill`), lines of 1 to 3 pixels at any angle (`gfx_line`),
a ring and a disc with soft edges (`gfx_ring`, `gfx_disc`), light added rather than painted (`gfx_glow`), text in the
3x5 font (`micro_text`) and a cube from four-cornered polygons (`gfx_poly`), lit by the angle of each face. A tap turns
the cube back.

## Credits

The renderer, the font, the screen and touch code and the alignment are cut from OWLOS Flight Radar (MIT licence). The
CYD's second and third screen start-ups come from rzeldent/platformio-espressif32-sunton, the first from Espressif's
esp_lcd_ili9341, the GC9A01's from ViewOwl. The aquarium is our own: no picture or code of another aquarium is in it.
