#include "plot.h"

#include <math.h>

/* one drawing at a time uses these: the points of a run in pixels, their slopes, the line at each column */
static float s_px[OWL_SERIES_MAX];
static float s_py[OWL_SERIES_MAX];
static float s_m[OWL_SERIES_MAX];
static float s_ys[OWL_SCREEN_MAX_W + 2];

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

float plot_x(const plot_box *b, float at)
{
    return b->x0 + clampf((at - b->from) / b->span, 0.0f, 1.0f) * (b->x1 - b->x0);
}

float plot_y(const plot_box *b, float v)
{
    const float range = b->hi > b->lo ? b->hi - b->lo : 1.0f;
    return b->y1 - clampf((v - b->lo) / range, 0.0f, 1.0f) * (b->y1 - b->y0);
}

void plot_range(const owl_point *p, int n, float *lo, float *hi)
{
    *lo = n > 0 ? p[0].min : 0.0f;
    *hi = n > 0 ? p[0].max : 1.0f;
    for (int i = 1; i < n; i++) {
        *lo = fminf(*lo, p[i].min);
        *hi = fmaxf(*hi, p[i].max);
    }
}

/* the shortest time between two points: a step (a series has a point a step at most) */
static float step_of(const owl_point *p, int n, float span)
{
    float step = 0.0f;
    for (int i = 1; i < n; i++) {
        const float d = (float)(p[i].at - p[i - 1].at);
        if (d > 0.0f && (step == 0.0f || d < step)) {
            step = d;
        }
    }
    return step > 0.0f ? step : span / 96.0f;
}

/* the slopes at the points of a run for monotone cubics: Fritsch and Butland's weighted harmonic mean of the
 * two sides' slopes, none where the line turns */
static void slopes(int n)
{
    if (n < 2) {
        s_m[0] = 0.0f;
        return;
    }
    for (int k = 0; k < n; k++) {
        if (k == 0 || k == n - 1) {
            const int a = k == 0 ? 0 : n - 2;
            const float h = s_px[a + 1] - s_px[a];
            s_m[k] = h > 0.0f ? (s_py[a + 1] - s_py[a]) / h : 0.0f;
            continue;
        }
        const float h0 = s_px[k] - s_px[k - 1];
        const float h1 = s_px[k + 1] - s_px[k];
        const float d0 = h0 > 0.0f ? (s_py[k] - s_py[k - 1]) / h0 : 0.0f;
        const float d1 = h1 > 0.0f ? (s_py[k + 1] - s_py[k]) / h1 : 0.0f;
        if (d0 * d1 <= 0.0f) {
            s_m[k] = 0.0f;
            continue;
        }
        const float w0 = 2.0f * h1 + h0;
        const float w1 = h1 + 2.0f * h0;
        s_m[k] = (w0 + w1) / (w0 / d0 + w1 / d1);
    }
}

/* the line of the run at x, between its points k and k + 1 */
static float cubic_at(int k, float x)
{
    const float h = s_px[k + 1] - s_px[k];
    if (h <= 0.0f) {
        return s_py[k];
    }
    const float t = clampf((x - s_px[k]) / h, 0.0f, 1.0f);
    const float t2 = t * t;
    const float t3 = t2 * t;
    return (2.0f * t3 - 3.0f * t2 + 1.0f) * s_py[k] + (t3 - 2.0f * t2 + t) * h * s_m[k] + (-2.0f * t3 + 3.0f * t2) * s_py[k + 1] +
           (t3 - t2) * h * s_m[k + 1];
}

/* the glow under a line, fading to the foot: a column of pixels mixed toward col */
static void glow_under(canvas_t *cv, int x, float yc, int yfoot, uint32_t col, int a0)
{
    if (x < 0 || x >= cv->w) {
        return;
    }
    const float span = (float)yfoot - yc + 1.0f;
    int ya = (int)ceilf(yc);
    if (ya < cv->y0) {
        ya = cv->y0;
    }
    const int yb = yfoot < cv->y0 + cv->h - 1 ? yfoot : cv->y0 + cv->h - 1;
    for (int y = ya; y <= yb; y++) {
        const int a = (int)((float)a0 * (1.0f - ((float)y - yc) / span));
        if (a > 0) {
            uint32_t *row = gfx_row(cv, y);
            row[x] = gfx_mix(row[x], col, (uint32_t)a);
        }
    }
}

/* one run of points, from start to end (past its last), as pixels: its band, glow and line */
static void run(canvas_t *cv, const look_ink *ink, const plot_box *b, const owl_point *p, int start, int end, float step,
                const plot_style *st)
{
    const int n = end - start;
    for (int k = 0; k < n; k++) {
        s_px[k] = plot_x(b, (float)p[start + k].at);
        s_py[k] = plot_y(b, p[start + k].avg);
    }
    const int foot = (int)lroundf(b->y1);
    if (n == 1) {
        /* a lone step: a short stroke the width of its step */
        const float half = fmaxf(st->width, step / b->span * (b->x1 - b->x0) / 2.0f);
        gfx_line(cv, s_px[0] - half, s_py[0], s_px[0] + half, s_py[0], st->width, st->colour, 245);
        return;
    }
    slopes(n);
    const int xa = (int)ceilf(s_px[0]);
    const int xb = (int)floorf(s_px[n - 1]);
    if (xb < xa || xb - xa > OWL_SCREEN_MAX_W) {
        return;
    }
    int k = 0;
    int near = 0;
    for (int x = xa; x <= xb; x++) {
        while (k < n - 2 && (float)x > s_px[k + 1]) {
            k++;
        }
        s_ys[x - xa] = clampf(cubic_at(k, (float)x), b->y0, b->y1);
        if (st->band > 0 && !ink->mono) {
            while (near < n - 1 && fabsf(s_px[near + 1] - (float)x) < fabsf(s_px[near] - (float)x)) {
                near++;
            }
            const int ya = (int)lroundf(plot_y(b, p[start + near].max));
            const int yb = (int)lroundf(plot_y(b, p[start + near].min));
            gfx_vline(cv, x, ya, yb, st->colour, st->band);
        }
    }
    if (st->glow > 0 && !ink->mono) {
        for (int x = xa; x <= xb; x++) {
            glow_under(cv, x, s_ys[x - xa], foot, st->colour, st->glow);
        }
    }
    const int a = ink->mono ? 256 : 245;
    for (int x = xa + 1; x <= xb; x++) {
        gfx_line(cv, (float)(x - 1), s_ys[x - 1 - xa], (float)x, s_ys[x - xa], st->width, st->colour, a);
    }
}

bool plot_line(canvas_t *cv, const look_ink *ink, const plot_box *b, const owl_point *p, int n, const plot_style *st,
               float *last_x, float *last_y)
{
    if (n > OWL_SERIES_MAX) {
        n = OWL_SERIES_MAX;
    }
    if (n < 1 || b->span <= 0.0f) {
        return false;
    }
    const float step = step_of(p, n, b->span);
    if (gfx_touches(cv, (int)b->y0 - 12, (int)b->y1 + 2)) {
        int start = 0;
        for (int i = 1; i <= n; i++) {
            if (i < n && (float)(p[i].at - p[i - 1].at) <= step * 1.6f) {
                continue;
            }
            run(cv, ink, b, p, start, i, step, st);
            start = i;
        }
    }
    *last_x = plot_x(b, (float)p[n - 1].at);
    *last_y = plot_y(b, p[n - 1].avg);
    return true;
}

void plot_columns(canvas_t *cv, const look_ink *ink, const plot_box *b, const owl_point *p, int n, uint32_t colour)
{
    if (n > OWL_SERIES_MAX) {
        n = OWL_SERIES_MAX;
    }
    if (n < 1 || b->span <= 0.0f || !gfx_touches(cv, (int)b->y0 - 1, (int)b->y1 + 1)) {
        return;
    }
    const float step = step_of(p, n, b->span);
    const int foot = (int)lroundf(b->y1);
    for (int i = 0; i < n; i++) {
        if (p[i].avg <= 0.0f) {
            continue;
        }
        int left = (int)lroundf(plot_x(b, (float)p[i].at - step / 2.0f));
        int right = (int)lroundf(plot_x(b, (float)p[i].at + step / 2.0f));
        if (right - left >= 3) {
            right -= 1;
        }
        if (right <= left) {
            right = left + 1;
        }
        const int top = (int)lroundf(b->y1 - clampf(p[i].avg, 0.0f, 1.0f) * (b->y1 - b->y0));
        if (ink->mono) {
            gfx_fill(cv, left, top, right - left, foot - top + 1, colour, 256);
            continue;
        }
        gfx_fill(cv, left, top, right - left, foot - top + 1, colour, 110);
        gfx_hline(cv, left, right - 1, top, colour, 240);
    }
}

void plot_now(canvas_t *cv, const look_ink *ink, float x, float y, float r, uint32_t colour)
{
    if (ink->mono) {
        gfx_disc(cv, x, y, r, colour, 256);
        return;
    }
    gfx_glow(cv, x, y, r * 3.8f, colour, 170);
    gfx_disc(cv, x, y, r, ink->focus, 255);
}
