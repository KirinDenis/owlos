# twin

The panel's twin of a screen that a controller draws itself
(../../docs/ARCHITECTURE.md 11.3). The C that draws the screen on the
controller is built to WebAssembly: `owl_built`, `owl_screen`, `owl_gfx` and
`owl_proto`'s node, as the firmware builds them. With it, the panel's
Displays page draws the same picture in the browser.

## What it draws from

The twin draws from what the controller has, and nothing more:

- the wiring it runs, as the server sends it (../../docs/PROTOCOL.md 6): its
  node and its devices' values;
- the screen as its firmware holds it: the layout, then the settings (8.1);
- what the server sends it for the screen: the other controllers' values
  (8.2) and the histories (8.3);
- its own values as the server last heard them, and when.

The server gives all of these in one answer,
`GET /api/things/{id}/screens/{device}/twin` (../../server/README.md 6). The
page reads that answer again only when the display's `twin` changes: the
version of these bytes. The controller's own values come as they change,
with the live events (`value`). So state travels, never pixels.

The panel's screen editor (`screen.html`, ../../docs/ARCHITECTURE.md 11.4)
draws a screen before it is saved. Its bytes come the same way, from
`POST /api/things/{id}/screens/{device}/draft`: the screen of a dashboard
not yet saved, and the rest as `twin` gives it.

## The calls

`twin.h`:

```c
twin_wiring(bytes, n);                 /* the wiring: its node, its values cleared */
twin_screen(bytes, n);                 /* the screen: what the server sent for the one before is gone */
twin_values(bytes, n, utc_ms);         /* the other controllers' values, come at utc_ms */
twin_histories(bytes, n);              /* the histories */
twin_value("climate", "temperature", "21.5", at_ms);   /* one of its own, as a live event brings it */

if (twin_due(utc_ms, online)) {        /* the picture now differs from the one drawn last */
    const uint8_t *rgba = twin_draw(); /* twin_width() x twin_height(), R G B A from the top row down */
}

int n = twin_cells(out, most);         /* where the cells stand on the picture: 0 when none, or out too small */
```

`twin_cells` is for the screen editor, which lays its marks on the picture.
It writes the grid's columns, its rows and the count of tiles; then each cell,
row by row, as `x0 y0 x1 y1` in whole pixels (`x1`, `y1` past its last);
then each tile, in the screen's order, as its cell `x y`, its `w h` in cells
and its box. A box is the one the screen draws the tile in
(`owl_screen_cell`): the controller draws nothing in a box under 12 pixels
either way, and the editor says so.

The page's side is `server/web/js/twin.js`. It loads the module, hands it the
bytes, asks each second whether the picture changed, and puts each new
picture on a canvas; `cells()` gives `twin_cells` as `{columns, rows, cells,
tiles}`.

The card of a display that its controller draws shows the canvas once the
twin has drawn. Until then it shows the server's PNG, and it keeps the PNG
when the browser cannot run the module.

## Pixel for pixel

The twin widens each strip of 5-6-5 pixels, the ones the controller would
send its panel, to RGBA, as the server widens its own pictures
(`server/Owlos.Render/Rgb565.cs`). On a one-colour display each pixel is
white or black, as the panel's driver lights it (`gfx_lit565`).

The dither goes by a row's place on the screen, not by the strip it is in. So
the twin's strips, of their own height, give the same picture as the
controller's.

The server's PNG of the same screen is not that picture. It is the frame the
server would send: 5-6-5 with no dither, cut to its palette.

What the twin cannot know is when the controller itself last read a sensor.
It knows when the server heard a value change, so a value with a problem
shows its age as the server knows it. And the twin shows what the code
draws, not the glass: a panel's own colours need a camera.

## Building

```
BUILD.BAT        Windows: Emscripten from %EMSDK% (C:\emsdk when it is not set)
./build.sh       elsewhere: emcc on the PATH
```

Both build `server/web/twin/owltwin.js` and `owltwin.wasm` (about 200 KB),
with the flags in `emcc.args`: `-O2`, warnings as errors, an ES6 module
(`OwlTwin`) for the web only, no file system, no eval. The panel's
Content-Security-Policy lets this site's WebAssembly be compiled
(`'wasm-unsafe-eval'`) and nothing else.

## How it is checked

- `../pc/BUILD.BAT` builds `twin.c` into owltest with no Emscripten. owltest
  draws a screen from the bytes the server's own tests use, then draws the
  same screen the controller's way (`owl_built`, as `main/built.c` does). The
  two pictures are the same pixel for pixel, in colour (320x240) and in one
  colour (128x64). It checks too that `twin_cells` puts each tile where the
  controller draws it.
- The server's rig reads a screen's twin from the whole server: the screen's
  bytes are those of `built.bin`, and the rest is there
  (../../server/README.md 8). A draft of the same screen gives the same
  bytes, and says which layout its firmware holds.
- In the browser: the demo's Bedroom display, drawn by its twin, follows its
  values and its clock. Without the module, its card shows the server's
  picture.
