# owl_gfx

The renderer and the letters an OWLOS controller draws its own screens with
(docs/ARCHITECTURE.md, section 11.2). Plain C with no hardware in it: the
board, the PC preview (`firmware/pc`, `owlpreview`) and, later, the panel's
WebAssembly twin of the screen all build these same files.

## Where it comes from

A copy of the renderer of
[OWLOS Flight Radar](https://github.com/KirinDenis/OWLOS-FLIGHT-RADAR), taken
from its commit `a502237` (branch 0.19): `core/gfx.c`, `core/gfx.h`,
`core/font.c` and `core/font.h`. Flight Radar is under the MIT licence, whose
notice, with its authors, stays beside the copied code in `LICENSE-MIT.txt`.
OWLOS itself is under the GPL-3.0, which the MIT licence allows.

It is a copy, not a shared core. Each OWLOS repository keeps its own, and what
OWLOS learns about drawing goes back to the ESP32 skills
(`.claude/skills/esp32-ui-drawing`), so that the next one starts from it.

## How it draws

There is no frame buffer. A 320x240 frame is 150 KB in 16 bits, and a classic
ESP32 without PSRAM has about 110 KB in its biggest free block once WiFi is up.
So a screen is drawn once for each strip of rows into a 32-bit buffer
(0x00RRGGBB). Each strip is then dithered to RGB565 (`gfx_pack565`) and sent
to the panel by DMA while the next one is drawn.

Every primitive clips to the strip it is given and to the screen's width.
Edges are anti-aliased by their distance from the shape, and alpha runs from 0
to 256. On the ESP32-C3 and C6, which have no floating point unit, the
busiest loops take a whole-number way (`GFX_SOFT_FLOAT`).

```c
canvas_t cv = { strip, y0, rows, 320 };   /* the strip's pixels, its first row, rows, width */
gfx_fill(&cv, 0, 0, 320, 240, RGB(13, 17, 23), 256);
font_text(&cv, &FONT_BOLD_38, 12, 40, "21.5", RGB(226, 232, 240), 256);
gfx_pack565(&cv, out, 1);                 /* 1: high byte first, as the SPI panels want */
```

A strip only reads what the frame worked out before it, so a picture drawn in
strips must come out exactly as the same picture drawn whole. `owlpreview`
draws each of its pictures in strips of 16 rows, in strips of 5 and whole, at
480x320, 320x240 and 240x240, and compares them pixel by pixel.

## What OWLOS changed

- **The width is the canvas's own** (`canvas_t.w`). In the radar it is the
  build's (`GFX_PW`), because a radar firmware drives one display. One OWLOS
  controller can drive two displays of different sizes, such as a 480x320
  ILI9486 and a 240x240 GC9A01 on one board.
- **The byte order is chosen at run time**: `gfx_pack565` takes `swap`, high
  byte first for an SPI panel, the chip's own order for an RGB bus.
- **Left out**: the radar's big face (its scaled glass), its moving layer, its
  e-paper letters, its profiling counters and its own fonts.
- **IRAM**: the hot loops go to IRAM (`GFX_HOT`, `GFX_DATA`), but not on the
  ESP32-S2, whose IRAM and DRAM are one memory and already nearly full.
- **`font_text_rim`** takes its one-pass way whenever it is given room for it,
  not only on the radar's big face.
- **FontBake** bakes a font at an em as well as at a figure cell (`em:10`),
  and its room for one letter grows with the size: at 128 pixels a figure
  past 42 pixels was cut.

The copied code keeps its own style. OWLOS's own code around it follows the
house style.

## The fonts

The letters are DejaVu Sans Condensed (`server/fonts`, with its licence),
the same faces the server draws its displays in, so a screen the controller
draws reads like one the server drew. They are baked to 4-bit coverage by
`firmware/tools/FontBake` (from Flight Radar's `tools/FontBake`), and
`firmware/tools/FontBake/BAKE.BAT` bakes them all again. DejaVu's figures are
all one width, so a value keeps its size and its place while its figures
change.

A font is named by its face and its em in pixels, the size the server sets
text at: `FONT_BOOK_10` is the server's Book at 10. The server draws any size;
a controller has these, and `owl_screen` takes the one nearest to the size the
server would use (`letters_font`).

| Fonts                     | Face | Ems, px                                  | What they hold                                    |
|---------------------------|------|------------------------------------------|---------------------------------------------------|
| `FONT_BOOK_8` to `_18`    | Book | every one from 8 to 18                   | Latin-1, Latin Extended-A, Cyrillic, punctuation  |
| `FONT_BOOK_21` to `_35`   | Book | 21, 24, 27, 30, 35                       | ASCII, the degree, the squares, micro, the minus  |
| `FONT_BOLD_8` to `_19`    | Bold | 8, 10, 11, 13, 16, 19                    | Latin-1, Latin Extended-A, Cyrillic, punctuation  |
| `FONT_BOLD_22`            | Bold | 22                                       | ASCII, Latin-1, the dashes, the quotes, the euro  |
| `FONT_BOLD_27` to `_38`   | Bold | 27, 32, 38                               | ASCII, the degree, the squares, micro, the minus  |
| `FONT_BOLD_35` to `_115`  | Bold | 35, 42, 46, 51, 58, 64, 70, 80, 89, 102, 115 | the figures, `+ , - . / : %`, the degree, the minus |

The small words come in every size a tile's words are (8 to 18 px), so a
label takes the room it takes on the server and is cut where the server cuts
it. A value is a tile's own and the biggest thing on it, so its figures come a
step of about a tenth apart. All of them together are about 690 KB of flash;
the firmware the server builds (docs/ARCHITECTURE.md, section 11.3) is to
carry only the sizes its displays use.

`MICRO` is the 3x5 pixel font of the OWL FLY games, drawn at whole-number
scales, for instrument marks.

A letter a font does not hold is drawn as `?`. `font_text_clip` fades a cut
name out over its last 12 pixels; `owl_screen` cuts as the server does, with
an ellipsis.
