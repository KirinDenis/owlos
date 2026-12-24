#include "shapes.h"

#include <math.h>

#define DEGREE 0.017453292519943295f   /* a degree in radians */

static float clamp01(float v)
{
    if (v < 0.0f) {
        return 0.0f;
    }
    if (v > 1.0f) {
        return 1.0f;
    }
    return v;
}

/* colour c over the pixel at alpha a (0 to 256) times the share k (0 to 1) of the pixel the shape covers */
static void put(uint32_t *px, uint32_t c, int a, float k)
{
    int alpha = (int)(k * (float)a + 0.5f);
    if (alpha <= 0) {
        return;
    }
    if (alpha >= 256) {
        *px = c;
    } else {
        *px = gfx_mix(*px, c, (uint32_t)alpha);
    }
}

void shape_round_rect(canvas_t *cv, float x0, float y0, float x1, float y1, float r, uint32_t c, int a)
{
    if (x1 - x0 < 1.0f || y1 - y0 < 1.0f) {
        return;
    }
    const float hx = (x1 - x0) / 2.0f;
    const float hy = (y1 - y0) / 2.0f;
    if (r > hx) {
        r = hx;
    }
    if (r > hy) {
        r = hy;
    }
    if (r < 0.0f) {
        r = 0.0f;
    }
    const int ya = (int)floorf(y0);
    const int yb = (int)ceilf(y1) - 1;
    if (!gfx_touches(cv, ya, yb)) {
        return;
    }
    int xa = (int)floorf(x0);
    int xb = (int)ceilf(x1) - 1;
    if (xa < 0) {
        xa = 0;
    }
    if (xb > cv->w - 1) {
        xb = cv->w - 1;
    }
    const float cx = x0 + hx;
    const float cy = y0 + hy;
    const float sx = hx - r;   /* the straight parts' half lengths */
    const float sy = hy - r;
    for (int y = ya; y <= yb; y++) {
        uint32_t *row = gfx_row(cv, y);
        if (row == NULL) {
            continue;
        }
        /* how far the pixel is past the straight part, across and down: past both, it is in a corner */
        const float qy = fabsf((float)y + 0.5f - cy) - sy;
        if (qy >= r + 0.5f) {
            continue;
        }
        const float middle = clamp01(0.5f + r - qy);
        for (int x = xa; x <= xb; x++) {
            const float qx = fabsf((float)x + 0.5f - cx) - sx;
            float k;
            if (qx <= 0.0f) {
                k = middle;
            } else if (qy <= 0.0f) {
                k = clamp01(0.5f + r - qx);
            } else {
                k = clamp01(0.5f + r - sqrtf(qx * qx + qy * qy));
            }
            put(&row[x], c, a, k);
        }
    }
}

void shape_arc(canvas_t *cv, float cx, float cy, float r, float w, float deg0, float deg1, uint32_t c, int a)
{
    if (deg1 < deg0) {
        float t = deg0;
        deg0 = deg1;
        deg1 = t;
    }
    if (deg1 - deg0 <= 0.0f || w <= 0.0f) {
        return;
    }
    if (deg1 - deg0 > 180.0f) {
        deg1 = deg0 + 180.0f;
    }
    const float half = w / 2.0f;
    const float outer = r + half + 1.0f;
    const float inner = r - half - 1.0f > 0.0f ? r - half - 1.0f : 0.0f;
    const int ya = (int)floorf(cy - outer);
    const int yb = (int)ceilf(cy + outer);
    if (!gfx_touches(cv, ya, yb)) {
        return;
    }
    /* the way round the circle at each end, clockwise: a pixel is in the arc when it is past the start's
     * radius that way and short of the end's. Two half planes meet in one wedge: at most half the circle */
    const float t0x = cosf(deg0 * DEGREE);
    const float t0y = sinf(deg0 * DEGREE);
    const float t1x = cosf(deg1 * DEGREE);
    const float t1y = sinf(deg1 * DEGREE);
    int xa = (int)floorf(cx - outer);
    int xb = (int)ceilf(cx + outer);
    if (xa < 0) {
        xa = 0;
    }
    if (xb > cv->w - 1) {
        xb = cv->w - 1;
    }
    for (int y = ya; y <= yb; y++) {
        uint32_t *row = gfx_row(cv, y);
        if (row == NULL) {
            continue;
        }
        const float dy = (float)y + 0.5f - cy;
        for (int x = xa; x <= xb; x++) {
            const float dx = (float)x + 0.5f - cx;
            const float d2 = dx * dx + dy * dy;
            if (d2 > outer * outer || d2 < inner * inner) {
                continue;
            }
            const float across = clamp01(half + 0.5f - fabsf(sqrtf(d2) - r));
            if (across <= 0.0f) {
                continue;
            }
            const float past_start = dx * t0x + dy * t0y;
            const float before_end = -(dx * t1x + dy * t1y);
            const float along = clamp01(past_start + 0.5f) * clamp01(before_end + 0.5f);
            put(&row[x], c, a, across * along);
        }
    }
}

/* the square of the distance from the point to the segment */
static float to_segment2(float px, float py, float ax, float ay, float bx, float by)
{
    const float vx = bx - ax;
    const float vy = by - ay;
    const float len2 = vx * vx + vy * vy;
    float t = 0.0f;
    if (len2 > 0.0f) {
        t = ((px - ax) * vx + (py - ay) * vy) / len2;
        t = clamp01(t);
    }
    const float ex = ax + vx * t - px;
    const float ey = ay + vy * t - py;
    return ex * ex + ey * ey;
}

void shape_trace(canvas_t *cv, const float *xs, const float *ys, int n, float w, uint32_t c, int a)
{
    if (n < 2) {
        return;
    }
    const float half = w / 2.0f;
    const float reach = half + 1.0f;
    float top = ys[0];
    float bottom = ys[0];
    for (int i = 1; i < n; i++) {
        top = fminf(top, ys[i]);
        bottom = fmaxf(bottom, ys[i]);
    }
    if (!gfx_touches(cv, (int)floorf(top - reach), (int)ceilf(bottom + reach))) {
        return;
    }
    int xa = (int)floorf(xs[0] - reach);
    int xb = (int)ceilf(xs[n - 1] + reach);
    if (xa < 0) {
        xa = 0;
    }
    if (xb > cv->w - 1) {
        xb = cv->w - 1;
    }
    int first = 0;   /* segment i joins point i to point i + 1; the first that can reach this column */
    for (int x = xa; x <= xb; x++) {
        const float px = (float)x + 0.5f;
        while (first < n - 2 && xs[first + 1] < px - reach) {
            first++;
        }
        int last = first;
        while (last < n - 2 && xs[last + 1] <= px + reach) {
            last++;
        }
        float lo = ys[first];
        float hi = ys[first];
        for (int i = first; i <= last; i++) {
            lo = fminf(lo, fminf(ys[i], ys[i + 1]));
            hi = fmaxf(hi, fmaxf(ys[i], ys[i + 1]));
        }
        const int ya = (int)floorf(lo - reach);
        const int yb = (int)ceilf(hi + reach);
        for (int y = ya; y <= yb; y++) {
            uint32_t *row = gfx_row(cv, y);
            if (row == NULL) {
                continue;
            }
            const float py = (float)y + 0.5f;
            float best = 1e30f;
            for (int i = first; i <= last; i++) {
                best = fminf(best, to_segment2(px, py, xs[i], ys[i], xs[i + 1], ys[i + 1]));
            }
            if (best > reach * reach) {
                continue;
            }
            put(&row[x], c, a, clamp01(half + 0.5f - sqrtf(best)));
        }
    }
}

void shape_band(canvas_t *cv, const float *xs, const float *top, const float *bottom, int n, uint32_t c, int a)
{
    if (n < 2) {
        return;
    }
    float lo = top[0];
    float hi = bottom[0];
    for (int i = 1; i < n; i++) {
        lo = fminf(lo, top[i]);
        hi = fmaxf(hi, bottom[i]);
    }
    if (!gfx_touches(cv, (int)floorf(lo), (int)ceilf(hi))) {
        return;
    }
    /* the columns whose middles are between the first point and the last */
    int xa = (int)ceilf(xs[0] - 0.5f);
    int xb = (int)floorf(xs[n - 1] - 0.5f);
    if (xa < 0) {
        xa = 0;
    }
    if (xb > cv->w - 1) {
        xb = cv->w - 1;
    }
    int i = 0;
    for (int x = xa; x <= xb; x++) {
        const float px = (float)x + 0.5f;
        while (i < n - 2 && xs[i + 1] < px) {
            i++;
        }
        float t = 0.0f;
        if (xs[i + 1] > xs[i]) {
            t = clamp01((px - xs[i]) / (xs[i + 1] - xs[i]));
        }
        float yt = top[i] + (top[i + 1] - top[i]) * t;
        float yb = bottom[i] + (bottom[i + 1] - bottom[i]) * t;
        if (yb < yt) {
            float s = yt;
            yt = yb;
            yb = s;
        }
        const int ra = (int)floorf(yt);
        const int rb = (int)ceilf(yb) - 1;
        for (int y = ra; y <= rb; y++) {
            uint32_t *row = gfx_row(cv, y);
            if (row == NULL) {
                continue;
            }
            /* the share of the pixel's height between the two lines */
            const float k = fminf((float)y + 1.0f, yb) - fmaxf((float)y, yt);
            put(&row[x], c, a, clamp01(k));
        }
    }
}

void shape_outside_circle(canvas_t *cv, float cx, float cy, float r, uint32_t c)
{
    for (int y = cv->y0; y < cv->y0 + cv->h; y++) {
        uint32_t *row = gfx_row(cv, y);
        if (row == NULL) {
            continue;
        }
        const float dy = (float)y + 0.5f - cy;
        /* the pixels further than a pixel inside the edge are inside: only the ones round it are worked out */
        int in_from = cv->w;
        int in_to = -1;
        if (fabsf(dy) < r - 1.0f) {
            const float half = sqrtf(r * r - dy * dy) - 1.0f;
            in_from = (int)ceilf(cx - half);
            in_to = (int)floorf(cx + half) - 1;
        }
        for (int x = 0; x < cv->w; x++) {
            if (x >= in_from && x <= in_to) {
                x = in_to;
                continue;
            }
            const float dx = (float)x + 0.5f - cx;
            const float k = clamp01(sqrtf(dx * dx + dy * dy) - r + 0.5f);
            put(&row[x], c, 256, k);
        }
    }
}
