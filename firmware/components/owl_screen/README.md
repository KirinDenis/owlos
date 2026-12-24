# owl_screen

A dashboard the controller draws on its own display (docs/ARCHITECTURE.md,
section 11.2), tile for tile as the server draws it in
`server/Owlos.Render` (`ScreenArt`, `TileArt`, `TileSizes`, `Letters`,
`Ticks`). Plain C over `owl_gfx`, with no hardware in it: the board, the PC
preview (`firmware/pc`, `owlpreview`) and the panel's twin of the screen
build these same files, so the three always show the same picture.

## The model

`owl_picture` is the server's `ScreenPicture`: the display's size, whether
it is round or one colour, the dashboard's grid of columns by rows, its tiles,
and the time on the display's own clock. Each `owl_tile` is the server's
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
```

## What it draws

The six kinds of tile of `server/Owlos.Domain/TileKind.cs`: a value (its
number or words big, the day under it, the day's range at its foot), a
gauge, a graph with its axes, a switch, a text and the clock. The look of a
value as it stands is one colour, one meaning, as on the server: live, stale
(dimmed, its age beside the label), waiting (the foot says so) and missing
(the foot says why).

A round display keeps the grid in the square inside its circle, but a screen
of one tile takes nearly the whole face with its words on the middle line, as
on a watch. A one-colour display draws no tile surfaces; its letters are
still the smooth ones for now, where the server's are hard.

## How it matches the server

- **The same numbers.** Every size, gap and step is the server's formula,
  rounded as the server rounds: `rintf`, a half to the even neighbour, as C#'s
  `MathF.Round` (`roundf` takes it away from nought, and 8.5 came out 9 where
  the server has 8).
- **The same letters at the sizes there are.** The fonts are the server's
  faces baked at every size a tile's small words come in, and its values a
  step of about a tenth apart (`owl_gfx/README.md`). A size is the biggest
  baked one up to a twentieth over the server's; a value that would not fit
  its room takes the next smaller.
- **Checked against the server's own picture.** `owlpreview` draws the
  panel demo's Home dashboard with made-up values like the demo's, to set
  beside the server's PNG of the same dashboard
  (`/api/things/{id}/screens/{device}/picture.png`).

## Files

| File         | What it is                                                       |
|--------------|------------------------------------------------------------------|
| `screen.c`   | the grid on the display, the shared sizes, the round glass      |
| `tiles.c`    | the six kinds of tile, the label and foot lines, the history     |
| `letters.c`  | a face at a size, widths, a text cut or wrapped, set on its line |
| `shapes.c`   | the rounded box, the arc, the line through points, the band      |
| `words.c`    | numbers with their thousands, units, ticks, times and dates      |
