# owl_built

A screen built into the firmware (docs/ARCHITECTURE.md 11.2, 11.4): the
controller draws a display's dashboard itself, from its own values, with no
picture from the server. Its layout is built in, the grid and each tile's kind
and place, and its CRC32 is the screen's key. Its settings come from the
server as the wiring does: the dashboard's name, each tile's title, the value
it shows, a gauge's ends, a graph's span, the display's clock. The bytes of both are in
docs/PROTOCOL.md 8.1. What only the server knows for the screen comes from it
too: the values of the other controllers on it (8.2) and the histories (8.3).

Plain C over `owl_screen` and `owl_proto`'s node, with no hardware in it: the
board (`main/built.c`), the PC board (`firmware/pc`, `owlpc --screen`), the PC
preview (`owlpreview`, `built-*`) and the panel's twin of the screen
(`firmware/twin`, built to WebAssembly) build these same files.

## The model

```c
owl_built_screen s;
size_t used;
owl_built_layout(&s, blob, n, &used);            /* the layout, as built in: its key */
owl_built_settings(&s, blob + used, n - used);   /* the settings: OWL_DONE_KEPT, or s keeps its own */

owl_built_run run = { .screen = s };
owl_built_wire(&run, 1, &node);                  /* after each wiring: its display's place, its values */

/* what only the server knows, as it sends it: OWL_DONE_KEPT, or what was kept stays */
owl_built_take_values(&run, bytes, n, utc_ms);   /* other controllers' values (docs/PROTOCOL.md 8.2) */
owl_built_take_histories(&run, bytes, n);        /* the histories, in whole steps (8.3) */
owl_built_forget(&run);                          /* new settings or a frame: both end */

/* each turn: a picture only when it differs from the one drawn last */
if (owl_built_due(&run, &node, ages, utc_ms, online, &frame)) {   /* utc_ms: OWL_NO_TIME before WELCOME */
    owl_built_draw(&frame.picture, work, out, pixels, put, ctx);   /* in strips, each one to put */
    run.signature = frame.signature;
    run.again = false;
}
```

- **Its own values** come from the node, as they are now, in the server's
  words: the number and its unit, a switch's On or Off. A value its device
  has not read yet says "Starting."; a device in trouble keeps its last number
  dimmed, with its age, and says what is wrong ("It does not answer.").
- **The clock** runs on the server's time from WELCOME, moved to the display's
  zone by the settings' offset and its next change, and says its zone
  ("UTC+1"); "--:--" before it has the time.
- **The band** at the top shows the dashboard's name, and ONLINE or OFFLINE as
  the controller's session with the server stands.
- **Another controller's value** comes from the server, in its words, as it
  changes (at most every 10 s): live; dimmed with its age when that
  controller is offline, or when this one is out of its session (the age of
  what it heard last); "Waiting for the controller." while a wish waits;
  why, when the controller or its value is no longer there. Until the server
  sends it: "Waiting for the server.".
- **A history** comes from the server in whole steps of the clock, closed
  steps only, recounted every 5 minutes: a graph's span, and a value's or a
  switch's day under it ("Day 19.1 to 23.3 °C", "On 19 % of the day"). The
  span stays the last hours up to now, so the steps since the last one sent
  stand empty at the right; the day's lowest and highest take in the value as
  it is now. A graph before its history says "Its history comes from the
  server.", one with no readings in its hours "No readings in this span".
  The controller keeps at most 8192 bytes of values; the server makes the
  steps fewer and longer to fit 16384 bytes of histories.
- **Drawn again** only when the picture's signature changes: a reading that
  comes with the same number redraws nothing.

## How it is checked

`firmware/pc`'s owltest reads the same layout, settings, values and
histories bytes as the server's `BuiltScreenTests`
(`server/tests/Owlos.Tests`), and both come to the same key, the same CRC
and the same tiles, so the two sides cannot drift apart unseen. owlpreview
draws a built screen (`built-*`, with the server's values and histories
`built-news-*`) in strips of 16 rows, of 5 and whole, and compares the three
pixel for pixel. The server's rig runs owlpc built with a screen of another
controller's value and a graph, and waits for both to be kept and drawn.
