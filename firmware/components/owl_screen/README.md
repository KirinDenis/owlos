# owl_screen

A dashboard as a display shows it (docs/ARCHITECTURE.md, section 11.2), in
the look of OWLOS Air Quality UI and Flight Radar: dark glass with a grid and
stars, chamfered plates with lit corners, the radar's HUD gauge, smooth
monotone graphs, and Cascadia figures standing on the golden line. Plain C
over `owl_gfx`, with no hardware in it. The board, the PC preview
(`firmware/pc`, `owlpreview`) and the server (`server/native`, the
`owlscreen` library its painter calls) all build these same files, so a
display shows the same picture whether its controller draws it or the server
does.

## The model

`owl_picture` is the server's `ScreenPicture`: the display's size, whether
it is round or one colour, the dashboard's name and grid of columns by rows,
its tiles, the time on the display's own clock and its offset from UTC, and
whether its controller is online. Each `owl_tile` is the server's
`PictureTile`, its words already made (`"21.6"`, `"°C"`,
`"Day 20.1 to 22.5 °C"`), so the drawing only lays them out: the value's
words come from where the value is known, the controller's own values from
the controller, the others from the server.

```c
owl_plan plan;
owl_screen_plan(&picture, &plan);              /* once a frame: where each tile goes, the shared sizes */
for (int y0 = 0; y0 < h; y0 += ROWS) {
    canvas_t cv = { strip, y0, ROWS, w };
    owl_screen_strip(&cv, &picture, &plan);    /* each strip only reads the plan */
    gfx_pack565(&cv, out, 1);
    /* ... send out to the panel ... */
}

int16_t box[4];
owl_screen_cell(&picture, x, y, w, h, box);    /* where w by h cells from cell x, y stand: x0 y0 x1 y1 */
```

`owl_screen_cell` gives the box the plan gives a tile of those cells, in
whole pixels, for a place no tile holds as well: the panel's screen editor
marks its free cells with it (../../twin, `twin_cells`).

## What it draws

- **The glass**: a gradient, a grid every 16 pixels, a vignette and a few
  stars, in one of two inks, ARCTIC (the house blue) and NIGHT, and a third
  for one-colour displays, lit lines on black.
- **The band** at the top of a screen big enough for it: the dashboard's
  name, a hatch, and ONLINE or OFFLINE with its dot.
- **The six kinds of tile** of `server/Owlos.Domain/TileKind.cs`, each on
  its plate: a value (its number big on the golden line, its unit beside it,
  the day under it, the day's range at its foot), a gauge (the radar's HUD:
  bezel, ticks, an arc with a glowing head), a graph (its scale, its hours
  on the display's clock, its peak ringed, NOW at its end), a switch, a text
  and the clock with its date and zone.
- **The look of a value as it stands**, one colour, one meaning: live, stale
  (dimmed, its age beside the name), waiting and missing (the foot says
  why), and pending on a controller that has just started.

A history runs from its span before its end to its end; its points are at
seconds from its start. A tile's `late_s` says how far before now that end
is: a controller that has its history in whole steps from the server keeps
the span the last hours up to now, so the steps since stand empty at the
right, and the points older than the span are not drawn. The server draws
its own pictures with `late_s` 0.

Every figure is one width, and a tile's number takes its size from a
reference ("88.8"), not from its own figures, so a value keeps its size and
its place while it changes, and the tiles of one screen take one size.

A gauge's ring may be bigger than its plate: it passes the plate's bottom
edge, through a gap left open in that edge, into the rows free under the tile.

A round display keeps the grid in the square inside its circle, but a screen
of one tile takes nearly the whole face, as on a watch; outside the circle
is black, its edge smooth.

## Files

| File       | What it is                                                              |
|------------|-------------------------------------------------------------------------|
| `screen.c` | the grid on the display, the band, the round glass                      |
| `tiles.c`  | the six kinds of tile, their name and foot lines                        |
| `look.c`   | the inks, the glass, the chamfered plates                               |
| `type.c`   | the faces: MICRO's words, the figures on their line, a face that fits   |
| `hud.c`    | the gauge: bezel, ticks, track and arc                                  |
| `plot.c`   | a history: its monotone line, its band, its columns, its now            |
| `words.c`  | numbers with their thousands, units, ticks, times and dates             |
