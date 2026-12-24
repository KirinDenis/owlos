/* look: the glass a screen is drawn on, as OWLOS Air Quality UI draws its own (its core/ui.c): the palettes,
 * the background - a gradient darker at the edges, a faint grid, dust - and a tile's plate. */
#pragma once
#include <stdbool.h>

#include "owl_screen.h"

/* a palette. Every colour has one meaning in all of them:
 *   prim    the instrument: rings, scales, curves, the tiles' names
 *   quiet   the instrument, quieter: ticks, frames, the grid
 *   focus   what is read first: the numbers
 *   dim     the words round them; a number not to be trusted yet
 *   good    linked
 *   wait    on its way: a sensor warming up, a value still to come, a value grown old
 *   alarm   wrong */
typedef struct {
    bool mono;                  /* one colour: no glass, no glow; what is drawn faint is not drawn at all */
    uint32_t bg0, bg1, glass, panel;
    uint32_t prim, quiet, focus, dim;
    uint32_t good, wait, alarm;
} look_ink;

extern const look_ink LOOK_ARCTIC;
extern const look_ink LOOK_NIGHT;
extern const look_ink LOOK_MONO;

/* the palette of a picture */
const look_ink *look_of(const owl_picture *p);

/* the glass behind everything, the whole width of the strip: w by h is the display's size */
void look_background(canvas_t *cv, const look_ink *ink, int w, int h);

/* a box with its top left and bottom right corners cut by k, filled and drawn round */
void look_chamfer(canvas_t *cv, int x, int y, int w, int h, float k, uint32_t fill, int fill_a, uint32_t line, int line_a);

/* a tile's plate: the Air Quality UI's card with its top left and bottom right corners cut and lit. open_l <
 * open_r leaves its bottom edge open between them, where a gauge's ring goes through it */
void look_plate(canvas_t *cv, const look_ink *ink, int x, int y, int w, int h, float open_l, float open_r);
