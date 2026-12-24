# Living scenes: an aquarium on a small screen

A scene that lives on its own and answers a finger, drawn by the strip renderer with no sprites and no framebuffer.
The example is [decomposition/gfx-three-targets](../../decomposition/gfx-three-targets/README.md), folder `aquarium/`:
`tank.c` moves the world and works out every shape once a frame, `tank_draw.c` draws them strip by strip. The same
files build for the 2.8" and 3.5" CYDs, the round 1.28" ESP32-C3, a PC and a web page.

How sure: (P) built for the three boards, run and looked at on the PC and in the browser, run on both CYDs; not yet on
the round one (2026-12-02). (M) where it says measured, on the PC or the board it names. (R) reasoned.

## The split: a model, a look, a drawing

- **The model moves in fixed steps of 10 ms** (`TICK_MS`), however fast the frames come. A slow board shows the same
  tank with fewer frames; the PC, the page and the board show the same fish at the same time. A frame runs as many
  ticks as time has passed, at most 300 (3 s): a page that slept or a board that stalled skips ahead instead of running
  minutes of catch-up. (P)
- **A slow movement takes its angle from the whole milliseconds**: `phase_at(now, period_ms)` is `2 PI (now % period)
  / period`, never the seconds since the start times a speed. `sinf` in the boards' C library (newlib) reduces an angle
  past 2^7 PI / 2, about 201 rad, by a far slower path, and the seconds since boot pass that within minutes. With
  `sinf(t * 1.3f)` and the like, the world's time per frame went from 5 to 40 ms on the 2.8" CYD in four and a half
  minutes with nobody touching it, in steps at 20 s, 155 s and 223 to 262 s, each where one wave crossed 201 rad; on the
  3.5" from 13 to 57 ms (M, both boards). A phase that runs on, like the tail's beat, is wrapped at whole turns of every
  multiple it is used at: 20 PI serves 1, 0.7 and 1.4 times it. The PC's 30 s session never got past 201 rad, so only
  the board's log for minutes showed it. A float that only grows also loses small steps after hours (R).
- **All chance comes from one seeded xorshift32**, called only by the model. The drawing never asks for a random number:
  the sand's grain is a hash of the pixel's x and y. That is why the web build gives the PC's pixels exactly (M: both
  scenes at 3000 ms, every channel of every pixel).
- **Once a frame, the look**: every fish's discs, fins and box, every blade's joints, the surface's row at each column,
  the rays, the order of the fish from back to front, the lid's text. A strip only reads this and draws.
- **Every element is guarded by its rows** (`gfx_touches` with a box worked out in the look): a fish that is not in a
  strip costs one comparison there. The box holds everything the element paints, line widths too: the air stone's tube
  reached the lid at 480x320 while its range began 5 rows lower, so the upper half of the first strip left the tube's
  end out. Only the halves check found it (M).
- The PC session draws each shot in strips, in half strips (as the ESP32's two cores draw them) and whole, and they
  must be the same pixel for pixel. A drawing that changes anything shows at once (M: every shot SAME).

## Fish from discs, not sprites

Sprites would need every species at every angle and size, would not bend, and would cost RAM the CYD does not have. A
fish here is a few numbers turned into shapes each frame. (P)

- **The body is 10 discs along a spine**, radii from a profile table (half height along the body, nose to tail:
  `0.18 + 0.82 sin(pi (0.12 + 0.88 s^0.75))`). A second pass of smaller discs shifted up in a darker colour is the back,
  one shifted down in a lighter colour is the belly. Overlapping anti-aliased discs give a smooth outline for free.
- **The spine bends in a wave that runs back** to the tail, small at the head and big at the tail
  (`0.035 L s^2 sin(phase - 2.2 s)`). The tail fin rides on the last joint.
- **The tail beats faster the faster the fish swims**: the phase goes on at `0.8 + 2.6 v` beats a second, v the speed
  against the species' own. At rest it only breathes.
- **Fins are translucent triangles and polygons** (alpha 150 to 180, the water shows through). A forked tail is two
  triangles, a fan tail a six-cornered polygon. Seen from the side a tail beats towards us and away, so its length
  follows `0.55 + 0.45 |cos(phase)|` while it swings by `sin(phase)`. The dorsal and anal fins are triangles whose tips
  lean back and flutter at 0.7 of the tail's beat (tall on the angelfish, a species' numbers say how tall and where).
  The side fin rows at 1.4 times the beat, which is what keeps a hovering fish alive.
- **Markings are the species**: the neon's stripe with an added glow, strongest side-on and dimming mid-turn, and its
  red rear half; the angelfish's dark bands; the cory's spots and feelers; a gill line; a white eye with its pupil
  towards the way the fish faces and a glint. Colours are given as they look near the front glass.

## Turning, pitch and depth

- **A turn is a mirror by `cos(yaw)`**: every point's x offset from the fish's centre is multiplied by it while yaw goes
  from 0 to pi in 0.45 s. Seen from the side the body narrows to a sliver and opens the other way, which is how a real
  fish turning looks from the side. It slows while it turns (its speed along the old way shrinks each tick). (P)
- **Pitch comes from the velocity**: `atan2(vy, |vx| + 8 px)`, kept within 0.35 rad and smoothed. Fish swim level,
  mostly: the climb is limited to 0.55 of the speed, except when coming for food and for bottom fish. A steeper pitch
  read as a fish falling. (P, seen in shots)
- **Depth without 3D**: each fish has z from 0 (at the front glass) to 1 (at the back). It is drawn smaller
  (`1 - 0.28 z`) and fogged toward the water's colour at its row, and the fish are drawn deepest first. Fish more than
  0.3 apart in z pass through each other; only nearer ones push apart. (P)
- **Plants in three layers**: a back layer hazed into the water, drawn before the fish; a middle layer drawn between the
  far fish and the near ones (split at z 0.5); a front layer darker, over everything. Fish then swim among the plants,
  not on top of a picture. (P)

## Life without a finger

- **Each fish has a mode**: swim to a target, hover, rest, come to food, gulp. Targets are picked inside the species'
  zone: platies near the top, angelfish in the middle, corys on the sand, where they rest and now and then rise to the
  surface for air and go down again. (P)
- **Arriving slows**: the wanted speed is the species' speed times the distance over 14 px, at most 1. Velocity eases
  toward the wanted one (`dt * 2.4` a tick), so starts and stops are soft.
- **A school is a leader and places round it**: the others keep their own offsets from the leader, mirrored when the
  leader faces left, hurry when far from their place and never hover alone. A push apart keeps two fish from sitting in
  one another. Eight neons read as a school; fewer read as fish that happen to be near. (P)
- **Bubbles**: an air stone lets them go in little bursts (one gap in seven is 10 to 30 ms, the rest 60 to 170 ms),
  sizes skewed small (`rnd * rnd`). Each speeds up as it rises to a top speed by its size, wobbles sideways by a sine of
  its own, grows a little, and pops at the surface as a ring for 260 ms. Tiny pearls leave the leaf tips now and then. A
  fixed pool of 56, no allocation. (P)
- **Light and water**: the water's colour is a table by row (three stops, light under the surface, deep blue at the
  bottom). Five rays from the lamp are added light (`gfx_add`), their place, width and strength drifting slowly. The
  surface is the sum of two slow waves, anti-aliased, with a light line under it. Motes drift. The lid has its lamp line
  and a thermometer that moves 0.35 degrees round 25 over 90 s. (P)
- **Plants sway as a wave that runs up the blade**: each of 9 joints bends by `u^1.2` of the sway (the tip most) at a
  phase that lags 0.45 per joint. A ribbon long enough to reach the surface lies along it. The bend and leaf-width
  tables are made once. (P)
- **Calm.** Everything that moves on its own moves slowly; nothing flashes. Only a finger makes something fast.

## A finger in the tank

- **Only a new press counts** (down while it was up): a finger held down is one tap, not a stream of food.
- **A pinch of food**: five flakes where the finger was, kept inside the water. They sink slowly and rock, and lie on
  the sand when they reach it.
- **The near fish notice first**: each fish is called after `120 ms + 3 ms a pixel of its distance + up to 0.5 s`, so
  the news goes across the tank as a wave instead of every fish turning at once. (P, seen in the shots after a tap)
- **Each goes for its nearest flake** at 2.2 times its speed (bottom fish only for flakes on the sand), eats it in
  300 ms when its mouth reaches it, and goes for the next. With nothing left 1.5 s after the last food, it goes back to
  its own life.
- **The glass answers too**: a ring grows from the finger over 0.6 s and fades.
- **On the board the touch is read after every strip and handed over between frames** (`esp32/main/main.c`): a quick
  tap that comes and goes inside one frame still reaches the scene as a press and a lift, and the scene's state never
  changes while strips draw.

## Sizes and the round glass

- Every size is in design pixels of a 240-row screen times `SC = GFX_H / 240`: the tank fills 320x240, 480x320 and
  240x240 with the same look. (P: shots at all three)
- On a round glass (`GFX_ROUND`) the scene stays whole, a porthole; only the words move to the middle, where the circle
  has room for them. (P)

## What it costs

On a PC the WebAssembly build takes 1.28 ms for a 320x240 aquarium frame in 24-row strips, the basics 0.24 ms (M: node,
501 frames each), so the aquarium is about five times the basics' work.

On the boards, two cores drawing halves of each strip, SPI at 40 MHz (M: the example's 5 s log, over five minutes with
taps, after the angle fix above):

- the 2.8" CYD (320x240, 24-row strips): 15.0 to 15.6 frames a second, the world 6 ms a frame, the strips 56 to 59 ms;
- the 3.5" CYD (480x320, 20-row strips): 9.2 to 9.6 frames a second, the world 8 to 9 ms, the strips 94 to 99 ms.

No strip waited. The wire alone needs about 31 ms for 320x240 and 61 ms for 480x320, so the drawing sets the pace, not
the bus (R): a cure starts in `tank_draw.c`, not in the SPI clock.

The model's floats are cheap on the CYD's ESP32; on the C3 they are done in software, so the model and the look are the
parts to watch there (R). Read the 5 s log the example prints before curing anything (frame-and-speed.md).

## Not done yet

- The sound of the tank: planned as its own example.
- The round board: built, not run.
- A day and night of the lamp.
