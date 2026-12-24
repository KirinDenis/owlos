/* plot: a value's history drawn as the Air Quality UI's core/ui_graph.c draws its plots - a line through the
 * steps' averages, a glow under it fading to the foot, each step's lowest to highest faint behind it - with
 * monotone cubics (Fritsch and Butland, as the radar's weather graphs), so a line never swings past the values
 * it joins. A gap longer than a step and a half breaks the line: no line is drawn where nothing was read. */
#pragma once
#include <stdbool.h>

#include "look.h"

typedef struct {
    float x0, x1;               /* the plot's left and right: its span's start and its end */
    float y0, y1;               /* its top and its foot */
    float span;                 /* the seconds from x0 to x1 */
    float lo, hi;               /* the values at y1 and at y0 */
    float from;                 /* the points' time at x0: 0, or a history's late_s - it starts that much later */
} plot_box;

typedef struct {
    uint32_t colour;
    float width;                /* the line's */
    int glow;                   /* the glow under it at the line, fading to nothing at the foot: 0 none */
    int band;                   /* each step's lowest to highest: 0 none */
} plot_style;

/* the lowest of the steps' lowest and the highest of their highest */
void plot_range(const owl_point *p, int n, float *lo, float *hi);

/* the line of the steps in the box. Returns whether there is a last point, and where it is */
bool plot_line(canvas_t *cv, const look_ink *ink, const plot_box *b, const owl_point *p, int n, const plot_style *st,
               float *last_x, float *last_y);

/* a bool's history: a column for each step, as high as the share of it the bool was true */
void plot_columns(canvas_t *cv, const look_ink *ink, const plot_box *b, const owl_point *p, int n, uint32_t colour);

/* now: a lit point with its glow, r its radius */
void plot_now(canvas_t *cv, const look_ink *ink, float x, float y, float r, uint32_t colour);

/* the y of a value in the box */
float plot_y(const plot_box *b, float v);

/* the x of a moment, in the points' seconds */
float plot_x(const plot_box *b, float at);
