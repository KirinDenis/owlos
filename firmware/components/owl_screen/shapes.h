/* shapes the tiles are drawn with that owl_gfx has not: a rounded rectangle, an arc stroked with straight
 * ends, a line through many points, the area between two such lines, and the dark past a round glass. Each
 * pixel is worked out once, from its distance to the shape, so a shape drawn see-through has no seams;
 * everything is clipped to the strip. Coordinates are pixels' edges: the pixel (x, y) covers x to x + 1. */
#pragma once
#include <stdint.h>

#include "gfx.h"

/* a rectangle from (x0, y0) to (x1, y1) with its corners rounded by r */
void shape_round_rect(canvas_t *cv, float x0, float y0, float x1, float y1, float r, uint32_t c, int a);

/* an arc of a circle round (cx, cy) of radius r, w wide, from deg0 to deg1 (0 up, clockwise, at most half
 * the circle), its ends cut straight along the radius, as a stroked arc's are */
void shape_arc(canvas_t *cv, float cx, float cy, float r, float w, float deg0, float deg1, uint32_t c, int a);

/* a line w wide through n points, x growing from each to the next, round at its joints and ends */
void shape_trace(canvas_t *cv, const float *xs, const float *ys, int n, float w, uint32_t c, int a);

/* the area between two lines through the same xs: top above, bottom below */
void shape_band(canvas_t *cv, const float *xs, const float *top, const float *bottom, int n, uint32_t c, int a);

/* everything outside the circle round (cx, cy) of radius r in colour c: a round display's corners */
void shape_outside_circle(canvas_t *cv, float cx, float cy, float r, uint32_t c);
