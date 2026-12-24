/* the drawing calls, every one clips to the current strip (see gfx.h) */
#include "gfx.h"
#include <math.h>

static inline int imin(int a, int b) { return a < b ? a : b; }
static inline int imax(int a, int b) { return a > b ? a : b; }

/* the rows ya..yb cut to the strip, 0 when nothing is left */
static int clip_rows(const canvas_t *cv, int *ya, int *yb)
{
    if (*ya < cv->y0) {
        *ya = cv->y0;
    }
    if (*yb > cv->y0 + cv->h - 1) {
        *yb = cv->y0 + cv->h - 1;
    }
    return *ya <= *yb;
}

static inline void plot(uint32_t *row, int x, uint32_t c, int a)
{
    if (a >= 256) {
        row[x] = c;
    } else if (a > 0) {
        row[x] = gfx_mix(row[x], c, (uint32_t)a);
    }
}

GFX_HOT void gfx_fill(canvas_t *cv, int x, int y, int w, int h, uint32_t c, int a)
{
    int x0 = imax(x, 0), x1 = imin(x + w, GFX_W) - 1;
    int ya = y, yb = y + h - 1;
    if (x0 > x1 || !clip_rows(cv, &ya, &yb)) {
        return;
    }
    for (int yy = ya; yy <= yb; yy++) {
        uint32_t *row = gfx_row(cv, yy);
        for (int xx = x0; xx <= x1; xx++) {
            plot(row, xx, c, a);
        }
    }
}

GFX_HOT void gfx_hline(canvas_t *cv, int x0, int x1, int y, uint32_t c, int a)
{
    uint32_t *row = gfx_row(cv, y);
    if (!row) {
        return;
    }
    if (x0 > x1) {
        int t = x0;
        x0 = x1;
        x1 = t;
    }
    x0 = imax(x0, 0);
    x1 = imin(x1, GFX_W - 1);
    for (int x = x0; x <= x1; x++) {
        plot(row, x, c, a);
    }
}

GFX_HOT void gfx_vline(canvas_t *cv, int x, int y0, int y1, uint32_t c, int a)
{
    if (x < 0 || x >= GFX_W) {
        return;
    }
    if (y0 > y1) {
        int t = y0;
        y0 = y1;
        y1 = t;
    }
    if (!clip_rows(cv, &y0, &y1)) {
        return;
    }
    for (int y = y0; y <= y1; y++) {
        plot(gfx_row(cv, y), x, c, a);
    }
}

uint32_t gfx_isqrt(uint32_t v)
{
    uint32_t r = 0, b = 1u << 30;
    while (b > v) {
        b >>= 2;
    }
    while (b) {
        if (v >= r + b) {
            v -= r + b;
            r = (r >> 1) + b;
        } else {
            r >>= 1;
        }
        b >>= 2;
    }
    return r;
}

/* the per-pixel work below is in whole numbers, 1/256 of a pixel: the ESP32-C3 has no floating
 * point unit and a float there costs tens of cycles. floats only set things up, once a call */
#define FX 256

/* a line as a capsule: the coverage of a pixel is its distance to the segment. along the line and
 * across it are kept in 1/256 px and step by an add a pixel; only the round ends need a root.
 * each row walks only the span the line can reach, or a long steep line would cost its whole box */
GFX_HOT void gfx_line(canvas_t *cv, float x0, float y0, float x1, float y1, float w, uint32_t c, int a)
{
    float hw = w * 0.5f;
    if (w < 1.0f) {                                    /* thinner than a pixel: a pixel, fainter */
        a = (int)(a * w);
        hw = 0.5f;
    }
    if (a <= 0) {
        return;
    }
    float reach = hw + 1.0f;
    int ya = (int)floorf(fminf(y0, y1) - reach), yb = (int)ceilf(fmaxf(y0, y1) + reach);
    if (!clip_rows(cv, &ya, &yb)) {
        return;
    }
    float minx = fminf(x0, x1) - reach, maxx = fmaxf(x0, x1) + reach;
    float dx = x1 - x0, dy = y1 - y0;
    float ady = fabsf(dy), len = gfx_sqrt(dx * dx + dy * dy);
    float ux = len > 1e-3f ? dx / len : 1.0f, uy = len > 1e-3f ? dy / len : 0.0f;
    /* along(x,y) = (x-x0)*ux + (y-y0)*uy, across = (x-x0)*-uy + (y-y0)*ux */
    const int32_t a_x = (int32_t)lroundf(ux * FX), a_y = (int32_t)lroundf(uy * FX);
    const int32_t a_0 = (int32_t)lroundf(-(x0 * ux + y0 * uy) * FX);
    const int32_t p_x = -a_y, p_y = a_x, p_0 = (int32_t)lroundf((x0 * uy - y0 * ux) * FX);
    const int32_t L = (int32_t)lroundf(len * FX), edge = (int32_t)lroundf((hw + 0.5f) * FX);
    for (int y = ya; y <= yb; y++) {
        float sa = minx, sb = maxx;
        if (ady > 0.5f && ady * 2.0f > fabsf(dx)) {
            /* steep: the line crosses this row near one x, look only round it */
            float t = ((float)y - y0) / dy;
            float xc = x0 + dx * t;
            float half = reach * len / ady + 1.0f;
            sa = fmaxf(minx, xc - half);
            sb = fminf(maxx, xc + half);
        }
        int xa = imax((int)floorf(sa), 0), xb = imin((int)ceilf(sb), GFX_W - 1);
        uint32_t *row = gfx_row(cv, y);
        int32_t al = a_x * xa + a_y * y + a_0, ac = p_x * xa + p_y * y + p_0;
        for (int x = xa; x <= xb; x++, al += a_x, ac += p_x) {
            int32_t d;
            if (al < 0 || al > L) {                    /* past an end: the distance to that end */
                uint32_t e = (uint32_t)(al < 0 ? -al : al - L), q = (uint32_t)(ac < 0 ? -ac : ac);
                if (e >= (uint32_t)edge || q >= (uint32_t)edge) {
                    continue;                          /* that far on either axis: no root needed */
                }
                d = (int32_t)gfx_isqrt(e * e + q * q);
            } else {
                d = ac < 0 ? -ac : ac;
            }
            int32_t cov = edge - d;
            if (cov <= 0) {
                continue;
            }
            plot(row, x, c, cov >= FX ? a : (a * cov) >> 8);
        }
    }
}

/* a soft dot at a spot between pixels, shared out over the 2x2 pixels round it */
GFX_HOT void gfx_dot(canvas_t *cv, float x, float y, uint32_t c, int a)
{
    int fx = (int)lroundf(x * 16.0f) - 8, fy = (int)lroundf(y * 16.0f) - 8;   /* the dot's centre is a pixel's */
    int ix = fx >> 4, iy = fy >> 4, wx = fx & 15, wy = fy & 15;
    for (int j = 0; j < 2; j++) {
        uint32_t *row = gfx_row(cv, iy + j);
        if (!row) {
            continue;
        }
        int ay = j ? wy : 16 - wy;
        for (int i = 0; i < 2; i++) {
            int px = ix + i;
            if (px < 0 || px >= GFX_W) {
                continue;
            }
            int k = a * ay * (i ? wx : 16 - wx) >> 8;
            if (k > 0) {
                plot(row, px, c, k);
            }
        }
    }
}

GFX_HOT void gfx_ring(canvas_t *cv, float cx, float cy, float r, float w, uint32_t c, int a)
{
    float hw = w * 0.5f;
    if (w < 1.0f) {
        a = (int)(a * w);
        hw = 0.5f;
    }
    float ro = r + hw + 1.0f, ri = r - hw - 1.0f;
    int ya = (int)floorf(cy - ro), yb = (int)ceilf(cy + ro);
    if (!clip_rows(cv, &ya, &yb)) {
        return;
    }
    for (int y = ya; y <= yb; y++) {
        float dy = (float)y - cy;
        if (fabsf(dy) > ro) {
            continue;
        }
        float xo = gfx_sqrt(ro * ro - dy * dy);
        float xi = (ri > 0.0f && fabsf(dy) < ri) ? gfx_sqrt(ri * ri - dy * dy) : -1.0f;
        int xa = imax((int)floorf(cx - xo), 0), xb = imin((int)ceilf(cx + xo), GFX_W - 1);
        uint32_t *row = gfx_row(cv, y);
        for (int x = xa; x <= xb; x++) {
            float dx = (float)x - cx;
            if (xi > 0.0f && fabsf(dx) < xi - 1.0f) {   /* jump over the hole inside */
                x = (int)floorf(cx + xi - 1.0f);
                continue;
            }
            float d = gfx_sqrt(dx * dx + dy * dy);
            float cov = hw + 0.5f - fabsf(d - r);
            if (cov <= 0.0f) {
                continue;
            }
            if (cov > 1.0f) {
                cov = 1.0f;
            }
            plot(row, x, c, (int)(a * cov));
        }
    }
}

GFX_HOT void gfx_disc(canvas_t *cv, float cx, float cy, float r, uint32_t c, int a)
{
    float ro = r + 1.0f;
    int ya = (int)floorf(cy - ro), yb = (int)ceilf(cy + ro);
    if (!clip_rows(cv, &ya, &yb)) {
        return;
    }
#if GFX_SOFT_FLOAT
    /* the C3: in whole numbers, 1/16 px. the coverage r + 0.5 - d is whole inside r - 0.5 and none
     * outside r + 0.5, which squares tell apart; only the pixels of the edge take a root */
    const int32_t cx16 = (int32_t)lroundf(cx * 16.0f), cy16 = (int32_t)lroundf(cy * 16.0f), r16 = (int32_t)lroundf(r * 16.0f);
    const int32_t out = r16 + 8, in = r16 - 8, out2 = out * out, in2 = in > 0 ? in * in : -1;
    if (out <= 0) {
        return;
    }
    const int xa = imax((int)floorf(cx - ro), 0), xb = imin((int)ceilf(cx + ro), GFX_W - 1);
    for (int y = ya; y <= yb; y++) {
        const int32_t dy = y * 16 - cy16, dy2 = dy * dy;
        if (dy2 >= out2) {
            continue;
        }
        uint32_t *row = gfx_row(cv, y);
        for (int x = xa; x <= xb; x++) {
            const int32_t dx = x * 16 - cx16, d2 = dx * dx + dy2;
            if (d2 >= out2) {
                continue;
            }
            if (d2 <= in2) {
                plot(row, x, c, a);
                continue;
            }
            const int32_t cov = out - (int32_t)gfx_isqrt((uint32_t)d2);   /* 1 .. 16 */
            plot(row, x, c, cov >= 16 ? a : (a * cov) >> 4);
        }
    }
#else
    for (int y = ya; y <= yb; y++) {
        float dy = (float)y - cy;
        int xa = imax((int)floorf(cx - ro), 0), xb = imin((int)ceilf(cx + ro), GFX_W - 1);
        uint32_t *row = gfx_row(cv, y);
        for (int x = xa; x <= xb; x++) {
            float dx = (float)x - cx;
            float cov = r + 0.5f - gfx_sqrt(dx * dx + dy * dy);
            if (cov <= 0.0f) {
                continue;
            }
            if (cov > 1.0f) {
                cov = 1.0f;
            }
            plot(row, x, c, (int)(a * cov));
        }
    }
#endif
}

/* a soft glow, added: (1 - d^2/r^2)^2, so no root. in 1/16 px, whole numbers */
GFX_HOT void gfx_glow(canvas_t *cv, float cx, float cy, float r, uint32_t c, int a)
{
    if (a <= 0 || r <= 0.5f) {
        return;
    }
    int ya = (int)floorf(cy - r), yb = (int)ceilf(cy + r);
    if (!clip_rows(cv, &ya, &yb)) {
        return;
    }
    const int32_t cx16 = (int32_t)lroundf(cx * 16.0f), cy16 = (int32_t)lroundf(cy * 16.0f);
    const int32_t r16 = (int32_t)lroundf(r * 16.0f), r2 = r16 * r16;
    const int32_t inv = (256 << 16) / r2;              /* d2 * inv >> 16 = 256 d2 / r2 */
    int xa = imax((int)floorf(cx - r), 0), xb = imin((int)ceilf(cx + r), GFX_W - 1);
    for (int y = ya; y <= yb; y++) {
        int32_t dy = y * 16 - cy16, dy2 = dy * dy;
        if (dy2 >= r2) {
            continue;
        }
        uint32_t *row = gfx_row(cv, y);
        for (int x = xa; x <= xb; x++) {
            int32_t dx = x * 16 - cx16, d2 = dx * dx + dy2;
            if (d2 >= r2) {
                continue;
            }
            int32_t f = 256 - ((d2 * inv) >> 16);
            int32_t k = (a * ((f * f) >> 8)) >> 8;
            if (k > 0) {
                row[x] = gfx_add(row[x], gfx_scale(c, (uint32_t)(k > 256 ? 256 : k)));
            }
        }
    }
}

/* a convex shape: the coverage of a pixel is its distance to the nearest edge. the edges are set
 * up once in floats, then each is a value in 1/256 px that steps by an add a pixel */
GFX_HOT static void convex(canvas_t *cv, const float *xy, int n, uint32_t c, int a)
{
    float area = 0;
    for (int i = 0; i < n; i++) {
        int j = (i + 1) % n;
        area += xy[2 * i] * xy[2 * j + 1] - xy[2 * j] * xy[2 * i + 1];
    }
    if (fabsf(area) < 1e-3f) {
        return;
    }
    float sgn = area > 0 ? 1.0f : -1.0f, minx = 1e9f, maxx = -1e9f, miny = 1e9f, maxy = -1e9f;
    int32_t ex[12], ey[12], e0[12];                    /* inside when ex*x + ey*y + e0 >= 0 */
    for (int i = 0; i < n; i++) {
        int j = (i + 1) % n;
        float x0 = xy[2 * i], y0 = xy[2 * i + 1], x1 = xy[2 * j], y1 = xy[2 * j + 1];
        float vx = x1 - x0, vy = y1 - y0, l = gfx_sqrt(vx * vx + vy * vy);
        if (l < 1e-4f) {
            l = 1e-4f;
        }
        float nx = -vy / l * sgn, ny = vx / l * sgn;
        ex[i] = (int32_t)lroundf(nx * FX);
        ey[i] = (int32_t)lroundf(ny * FX);
        e0[i] = (int32_t)lroundf(-(nx * x0 + ny * y0) * FX);
        minx = fminf(minx, x0);
        maxx = fmaxf(maxx, x0);
        miny = fminf(miny, y0);
        maxy = fmaxf(maxy, y0);
    }
    int ya = (int)floorf(miny) - 1, yb = (int)ceilf(maxy) + 1;
    if (!clip_rows(cv, &ya, &yb)) {
        return;
    }
    int xa = imax((int)floorf(minx) - 1, 0), xb = imin((int)ceilf(maxx) + 1, GFX_W - 1);
    for (int y = ya; y <= yb; y++) {
        uint32_t *row = gfx_row(cv, y);
        /* where on this row every edge leaves some coverage: edge i needs ex*x + c > -FX/2. a thin
         * turned shape fills a few pixels of its box a row, the rest is not walked */
        int sa = xa, sb = xb;
        for (int i = 0; i < n && sa <= sb; i++) {
            int32_t need = -FX / 2 + 1 - (ey[i] * y + e0[i]);
            if (ex[i] > 0) {
                sa = imax(sa, need / ex[i]);
            } else if (ex[i] < 0) {
                sb = imin(sb, need / ex[i]);
            } else if (need > 0) {
                sb = sa - 1;
            }
        }
        if (sa > sb) {
            continue;
        }
        int32_t e[12];
        for (int i = 0; i < n; i++) {
            e[i] = ex[i] * sa + ey[i] * y + e0[i];
        }
        for (int x = sa; x <= sb; x++) {
            int32_t m = e[0];
            e[0] += ex[0];
            for (int i = 1; i < n; i++) {
                if (e[i] < m) {
                    m = e[i];
                }
                e[i] += ex[i];
            }
            int32_t cov = m + FX / 2;
            if (cov <= 0) {
                continue;
            }
            plot(row, x, c, cov >= FX ? a : (a * cov) >> 8);
        }
    }
}

GFX_HOT void gfx_tri(canvas_t *cv, float x0, float y0, float x1, float y1, float x2, float y2, uint32_t c, int a)
{
    const float xy[6] = { x0, y0, x1, y1, x2, y2 };
    convex(cv, xy, 3, c, a);
}

GFX_HOT void gfx_poly(canvas_t *cv, const float *xy, int n, uint32_t c, int a)
{
    if (n < 3 || n > 12) {
        return;
    }
    convex(cv, xy, n, c, a);
}

void gfx_arc(canvas_t *cv, float cx, float cy, float r, float deg0, float deg1, float w, uint32_t c, int a)
{
    if (!gfx_touches(cv, (int)(cy - r - w - 1), (int)(cy + r + w + 1))) {
        return;
    }
    float span = deg1 - deg0;
    int n = (int)ceilf(fabsf(span) / 4.0f);            /* a segment every 4 degrees */
    if (n < 1) {
        n = 1;
    }
    float k = 3.14159265f / 180.0f;
    float px = cx + r * sinf(deg0 * k), py = cy - r * cosf(deg0 * k);
    for (int i = 1; i <= n; i++) {
        float d = (deg0 + span * (float)i / (float)n) * k;
        float qx = cx + r * sinf(d), qy = cy - r * cosf(d);
        gfx_line(cv, px, py, qx, qy, w, c, a);
        px = qx;
        py = qy;
    }
}

/* 4x4 ordered (Bayer) dither from 888 to 565. three lookup tables instead of this arithmetic were
 * slower on the board (10.8 ms a frame against 9.7) */
GFX_HOT void gfx_pack565(const canvas_t *cv, uint16_t *out, int swap)
{
    static const GFX_DATA uint8_t bayer[4][4] = {
        { 0, 8, 2, 10 }, { 12, 4, 14, 6 }, { 3, 11, 1, 9 }, { 15, 7, 13, 5 }
    };
    for (int r = 0; r < cv->h; r++) {
        const uint32_t *row = cv->px + r * GFX_W;
        const uint8_t *bm = bayer[(cv->y0 + r) & 3];
        uint16_t *o = out + r * GFX_W;
        for (int x = 0; x < GFX_W; x++) {
            uint32_t p = row[x];
            unsigned d = bm[x & 3];
            unsigned rr = (((p >> 16) & 255) + (d >> 1)) >> 3;
            unsigned gg = (((p >> 8) & 255) + (d >> 2)) >> 2;
            unsigned bb = ((p & 255) + (d >> 1)) >> 3;
            if (rr > 31) {
                rr = 31;
            }
            if (gg > 63) {
                gg = 63;
            }
            if (bb > 31) {
                bb = 31;
            }
            uint16_t v = (uint16_t)((rr << 11) | (gg << 5) | bb);
            o[x] = swap ? (uint16_t)((v >> 8) | (v << 8)) : v;
        }
    }
}

void gfx_rgba(const canvas_t *cv, uint8_t *out)
{
    for (int i = 0; i < cv->h * GFX_W; i++) {
        uint32_t p = cv->px[i];
        out[4 * i + 0] = (uint8_t)(p >> 16);
        out[4 * i + 1] = (uint8_t)(p >> 8);
        out[4 * i + 2] = (uint8_t)p;
        out[4 * i + 3] = 255;
    }
}
