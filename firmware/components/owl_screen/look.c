#include "look.h"

#include <math.h>
#include <stddef.h>

/* the Air Quality UI's palettes (its core/ui.c) */
const look_ink LOOK_ARCTIC = {
    .mono = false,
    .bg0 = RGB(3, 8, 18),
    .bg1 = RGB(9, 22, 46),
    .glass = RGB(16, 42, 82),
    .panel = RGB(8, 26, 54),
    .prim = RGB(92, 225, 255),
    .quiet = RGB(46, 130, 178),
    .focus = RGB(234, 247, 255),
    .dim = RGB(120, 160, 196),
    .good = RGB(70, 235, 170),
    .wait = RGB(255, 214, 70),
    .alarm = RGB(255, 72, 88),
};

const look_ink LOOK_NIGHT = {
    .mono = false,
    .bg0 = RGB(0, 0, 0),
    .bg1 = RGB(6, 1, 0),
    .glass = RGB(16, 4, 0),
    .panel = RGB(10, 2, 0),
    .prim = RGB(210, 70, 22),
    .quiet = RGB(95, 28, 8),
    .focus = RGB(255, 150, 80),
    .dim = RGB(150, 70, 32),
    .good = RGB(175, 140, 40),
    .wait = RGB(225, 150, 35),
    .alarm = RGB(255, 45, 20),
};

/* one colour: every ink lit, the ground dark */
const look_ink LOOK_MONO = {
    .mono = true,
    .bg0 = RGB(0, 0, 0),
    .bg1 = RGB(0, 0, 0),
    .glass = RGB(0, 0, 0),
    .panel = RGB(0, 0, 0),
    .prim = RGB(255, 255, 255),
    .quiet = RGB(255, 255, 255),
    .focus = RGB(255, 255, 255),
    .dim = RGB(255, 255, 255),
    .good = RGB(255, 255, 255),
    .wait = RGB(255, 255, 255),
    .alarm = RGB(255, 255, 255),
};

const look_ink *look_of(const owl_picture *p)
{
    if (p->mono) {
        return &LOOK_MONO;
    }
    return p->theme == OWL_THEME_NIGHT ? &LOOK_NIGHT : &LOOK_ARCTIC;
}

/* the grid's pitch and where its first line is, as the Air Quality UI's */
#define GRID 16
#define GRID_AT 8

static float clampf(float v, float lo, float hi)
{
    if (v < lo) {
        return lo;
    }
    if (v > hi) {
        return hi;
    }
    return v;
}

/* a row's colour: from bg0 at the top to bg1 at the foot, darker toward the top and the bottom */
static uint32_t row_colour(const look_ink *ink, int y, int h)
{
    const float t = h > 1 ? (float)y / (float)(h - 1) : 0.0f;
    const float v = ((float)y - (float)h / 2.0f) / ((float)h * 0.6f);
    const uint32_t c = gfx_mix(ink->bg0, ink->bg1, (uint32_t)(256.0f * (0.2f + 0.8f * t)));
    return gfx_scale(c, (uint32_t)(256.0f * clampf(1.0f - 0.45f * v * v, 0.3f, 1.0f)));
}

void look_background(canvas_t *cv, const look_ink *ink, int w, int h)
{
    if (ink->mono) {
        gfx_fill(cv, 0, cv->y0, cv->w, cv->h, ink->bg0, 256);
        return;
    }
    const uint32_t grid = gfx_scale(ink->quiet, 34);
    const uint32_t node = gfx_scale(ink->quiet, 80);
    const int vig = w / 8;                       /* the edges darken over an eighth of the width */
    for (int r = 0; r < cv->h; r++) {
        const int y = cv->y0 + r;
        uint32_t *row = cv->px + r * cv->w;
        const uint32_t base = row_colour(ink, y, h);
        const bool lined = y % GRID == GRID_AT;
        const uint32_t fill = lined ? gfx_add(base, grid) : base;
        for (int x = 0; x < cv->w; x++) {
            row[x] = fill;
        }
        const uint32_t col = gfx_add(base, lined ? node : grid);
        for (int x = GRID_AT; x < cv->w; x += GRID) {
            row[x] = col;
        }
        for (int e = 0; e < vig && e < cv->w / 2; e++) {
            const float v = 1.0f - (float)e / (float)vig;
            const uint32_t k = (uint32_t)(256.0f * (1.0f - 0.45f * v * v));
            row[e] = gfx_scale(row[e], k);
            row[cv->w - 1 - e] = gfx_scale(row[cv->w - 1 - e], k);
        }
    }
    /* the dust: a grain of light to every 1600 pixels, in the same places on every frame */
    const int stars = w * h / 1600;
    uint32_t s = 12345;
    for (int i = 0; i < stars; i++) {
        s = s * 1664525u + 1013904223u;
        const int x = (int)((s >> 8) % (uint32_t)w);
        s = s * 1664525u + 1013904223u;
        const int y = (int)((s >> 8) % (uint32_t)h);
        s = s * 1664525u + 1013904223u;
        const uint32_t a = 30 + (s >> 8) % 110;
        uint32_t *row = gfx_row(cv, y);
        if (row != NULL && x < cv->w) {
            row[x] = gfx_add(row[x], gfx_scale(ink->dim, a));
        }
    }
}

void look_chamfer(canvas_t *cv, int x, int y, int w, int h, float k, uint32_t fill, int fill_a, uint32_t line, int line_a)
{
    if (!gfx_touches(cv, y - 1, y + h)) {
        return;
    }
    const float x0 = (float)x;
    const float y0 = (float)y;
    const float x1 = (float)(x + w - 1);
    const float y1 = (float)(y + h - 1);
    if (fill_a > 0) {
        gfx_fill(cv, x, y, w, h, fill, fill_a);
    }
    gfx_line(cv, x0 + k, y0, x1, y0, 1.0f, line, line_a);
    gfx_line(cv, x1, y0, x1, y1 - k, 1.0f, line, line_a);
    gfx_line(cv, x1, y1 - k, x1 - k, y1, 1.0f, line, line_a);
    gfx_line(cv, x1 - k, y1, x0, y1, 1.0f, line, line_a);
    gfx_line(cv, x0, y1, x0, y0 + k, 1.0f, line, line_a);
    gfx_line(cv, x0, y0 + k, x0 + k, y0, 1.0f, line, line_a);
}

void look_plate(canvas_t *cv, const look_ink *ink, int x, int y, int w, int h, float open_l, float open_r)
{
    if (!gfx_touches(cv, y - 1, y + h)) {
        return;
    }
    const float x0 = (float)x;
    const float y0 = (float)y;
    const float x1 = (float)(x + w - 1);
    const float y1 = (float)(y + h - 1);
    const float k = 5.0f;          /* the cut corners */
    const float e = 10.0f;         /* how far the light runs from them along the edges */
    const int edge = ink->mono ? 256 : 150;
    if (!ink->mono) {
        gfx_fill(cv, x, y, w, h, ink->panel, 150);
    }
    gfx_line(cv, x0 + k, y0, x1, y0, 1.0f, ink->quiet, edge);
    gfx_line(cv, x1, y0, x1, y1 - k, 1.0f, ink->quiet, edge);
    gfx_line(cv, x1, y1 - k, x1 - k, y1, 1.0f, ink->quiet, edge);
    if (open_l < open_r) {
        gfx_line(cv, x1 - k, y1, open_r, y1, 1.0f, ink->quiet, edge);
        gfx_line(cv, open_l, y1, x0, y1, 1.0f, ink->quiet, edge);
    } else {
        gfx_line(cv, x1 - k, y1, x0, y1, 1.0f, ink->quiet, edge);
    }
    gfx_line(cv, x0, y1, x0, y0 + k, 1.0f, ink->quiet, edge);
    gfx_line(cv, x0, y0 + k, x0 + k, y0, 1.0f, ink->quiet, edge);
    if (ink->mono) {
        return;
    }
    gfx_line(cv, x0, y0 + k + e, x0, y0 + k, 1.0f, ink->prim, 230);
    gfx_line(cv, x0, y0 + k, x0 + k, y0, 1.0f, ink->prim, 230);
    gfx_line(cv, x0 + k, y0, x0 + k + e, y0, 1.0f, ink->prim, 230);
    gfx_line(cv, x1, y1 - k - e, x1, y1 - k, 1.0f, ink->prim, 230);
    gfx_line(cv, x1, y1 - k, x1 - k, y1, 1.0f, ink->prim, 230);
    gfx_line(cv, x1 - k, y1, x1 - k - e, y1, 1.0f, ink->prim, 230);
}
