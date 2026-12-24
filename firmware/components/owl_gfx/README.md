# owl_gfx

The renderer and the letters an OWLOS display is drawn with
(docs/ARCHITECTURE.md, section 11.2). Plain C with no hardware in it: the
board, the PC preview (`firmware/pc`, `owlpreview`), the server's painter
(`server/native`) and the panel's WebAssembly twin of the screen
(`firmware/twin`) all build these same files.

## Where it comes from

A copy of the renderer of
[OWLOS Flight Radar](https://github.com/KirinDenis/OWLOS-FLIGHT-RADAR), taken
from its commit `a502237` (branch 0.19): `core/gfx.c`, `core/gfx.h`,
`core/font.c` and `core/font.h`. Flight Radar is under the MIT licence, whose
notice, with its authors, stays beside the copied code in `LICENSE-MIT.txt`.
OWLOS itself is under the GPL-3.0, which the MIT licence allows.

The fonts in `fonts/` and `gfx_sector` with `gfx_sincos` come from
OWLOS Air Quality UI (MIT, the same author), whose screens are the look
OWLOS's screens take: its `core/font_*.c` copied as they are, and its
sector, whose width is the canvas's here.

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
font_text(&cv, &FONT_HUD, 12, 40, "21.5", RGB(226, 232, 240), 256);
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
- **One colour**: `gfx_lit565` says whether a one-colour panel (an SSD1306)
  lights a pixel of a 5-6-5 colour. The panel's driver and the panel's twin
  of the screen both go by it.
- **Left out**: the radar's big face (its scaled glass), its moving layer, its
  e-paper letters and its profiling counters.
- **IRAM**: the hot loops go to IRAM (`GFX_HOT`, `GFX_DATA`), but not on the
  ESP32-S2, whose IRAM and DRAM are one memory and already nearly full.
- **`font_text_rim`** takes its one-pass way whenever it is given room for it,
  not only on the radar's big face.

The copied code keeps its own style. OWLOS's own code around it follows the
house style.

## The fonts

The letters are Cascadia Mono, the face OWLOS Air Quality UI and Flight
Radar draw on their glass, baked to 4-bit coverage by the radar's
`tools/FontBake`. The tables are the Air Quality UI's, copied as they are and
never baked again here, so OWLOS's screens read like the house's other
screens. Cascadia Mono is (c) Microsoft, under the SIL Open Font License 1.1:
https://github.com/microsoft/cascadia-code. Every figure is one width, so a
value keeps its size and its place while its figures change.

| Font          | A letter or figure    | What it holds                                          |
|---------------|-----------------------|--------------------------------------------------------|
| `FONT_SMALL`  | 6 px, line 10         | Latin-1, Cyrillic: a note where MICRO lacks a letter   |
| `FONT_MEDIUM` | 8 px, line 14         | Latin-1, Cyrillic: a unit, a name MICRO cannot write   |
| `FONT_LABEL`  | 10 px, line 17        | Latin-1, Cyrillic: words a tile shows big              |
| `FONT_VAL`    | 13 px, '0' 15 high    | ASCII and the degree: a value in a small tile, words   |
| `FONT_BIG`    | 20 px, '0' 24 high    | the figures, `. - + :`, the degree, C and F            |
| `FONT_HUD`    | 22 px, '0' 26 high    | the figures, `. - + % / :` and the degree              |
| `FONT_HUGE`   | 34 px, '0' 42 high    | the figures, `. - + /` and the degree                  |
| `FONT_TEMP`   | 50 px, '0' 61 high    | the figures, `. -` and the degree                      |

All eight are about 100 KB of flash. A face without a colon has one drawn
by `owl_screen` from two of its points.

`MICRO` is the 3x5 pixel font of the OWL FLY games, drawn at whole-number
scales: the tiles' names, the marks and the band. Its 0 is plain, where
Cascadia's slashed 0 fills in at small sizes.

A letter a font does not hold is drawn as `?`; `owl_screen` chooses a face
that holds the words, and cuts a name with an ellipsis.
