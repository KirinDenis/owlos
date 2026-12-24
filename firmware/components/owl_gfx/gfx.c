// drawing primitives, everything clips to the current strip (see gfx.h)
#include "gfx.h"
#include <math.h>
#include <stddef.h>

static inline int imin(int a, int b) { return a < b ? a : b; }
static inline int imax(int a, int b) { return a > b ? a : b; }

// clip row range to the strip, returns 0 if nothing left
static int clip_rows(const canvas_t *cv, int *ya, int *yb)
{
    if (*ya < cv->y0) *ya = cv->y0;
    if (*yb > cv->y0 + cv->h - 1) *yb = cv->y0 + cv->h - 1;
    return *ya <= *yb;
}

static inline void plot(uint32_t *row, int x, uint32_t c, int a)
{
    if (a >= 256) row[x] = c;
    else if (a > 0) row[x] = gfx_mix(row[x], c, (uint32_t)a);
}

GFX_HOT void gfx_fill(canvas_t *cv, int x, int y, int w, int h, uint32_t c, int a)
{
    int x0 = imax(x, 0), x1 = imin(x + w, cv->w) - 1;
    int ya = y, yb = y + h - 1;
    if (x0 > x1 || !clip_rows(cv, &ya, &yb)) return;
    if (a >= 256 || a <= 0) {
        for (int yy = ya; yy <= yb; yy++) {
            uint32_t *row = gfx_row(cv, yy);
            for (int xx = x0; xx <= x1; xx++) plot(row, xx, c, a);
        }
        return;
    }
    /* see-through: mixed once for each run of the same pixel under it, not once a pixel. a box over a plain ground, a
     * label's card on the moving layer's empty band, is one mix (as plot's, the same pixels) */
    uint32_t under = 0, mixed = gfx_mix(0, c, (uint32_t)a);
    for (int yy = ya; yy <= yb; yy++) {
        uint32_t *row = gfx_row(cv, yy);
        for (int xx = x0; xx <= x1; xx++) {
            const uint32_t d = row[xx];
            if (d != under) {
                under = d;
                mixed = gfx_mix(d, c, (uint32_t)a);
            }
            row[xx] = mixed;
        }
    }
}

GFX_HOT void gfx_hline(canvas_t *cv, int x0, int x1, int y, uint32_t c, int a)
{
    uint32_t *row = gfx_row(cv, y);
    if (!row) return;
    if (x0 > x1) { int t = x0; x0 = x1; x1 = t; }
    x0 = imax(x0, 0); x1 = imin(x1, cv->w - 1);
    for (int x = x0; x <= x1; x++) plot(row, x, c, a);
}

GFX_HOT void gfx_vline(canvas_t *cv, int x, int y0, int y1, uint32_t c, int a)
{
    if (x < 0 || x >= cv->w) return;
    if (y0 > y1) { int t = y0; y0 = y1; y1 = t; }
    if (!clip_rows(cv, &y0, &y1)) return;
    for (int y = y0; y <= y1; y++) plot(gfx_row(cv, y), x, c, a);
}

// diagonal stripes, the "caution tape" bars like on the reference HUDs
GFX_HOT void gfx_hatch(canvas_t *cv, int x, int y, int w, int h, uint32_t c, int a)
{
    int x0 = imax(x, 0), x1 = imin(x + w, cv->w) - 1;
    int ya = y, yb = y + h - 1;
    if (x0 > x1 || !clip_rows(cv, &ya, &yb)) return;
    for (int yy = ya; yy <= yb; yy++) {
        uint32_t *row = gfx_row(cv, yy);
        for (int xx = x0; xx <= x1; xx++)
            if (((xx + yy) & 3) < 2) plot(row, xx, c, a);
    }
}

uint32_t gfx_isqrt(uint32_t v)
{
    uint32_t r = 0, b = 1u << 30;
    while (b > v) b >>= 2;
    while (b) {
        if (v >= r + b) { v -= r + b; r = (r >> 1) + b; }
        else r >>= 1;
        b >>= 2;
    }
    return r;
}

/* the per-pixel work below is in whole numbers, 1/256 of a pixel: the ESP32-C3 has no floating
 * point unit and a float there costs tens of cycles. floats only set things up, once a call */
#define FX 256

/* the pixels a line walks on a row: a steep one only round where it crosses the row, reach * len / ady + 1 either side
 * of it. in floats a row, as ever, but on the C3: there tens of floats a row were much of a glowing line's time, so it
 * is worked out once a call in 1/65536 px and a row is an add, a pixel wider either way, past which none has coverage.
 * not elsewhere: far out on the 1280 wide glass the whole number distance to the line is off by up to 2 px, and a
 * wider walk there drew pixels the floats' span leaves out */
typedef struct {
    int steep, xmin, xmax;
#if GFX_SOFT_FLOAT
    int32_t c0, k, half;
#else
    float x0, y0, dx, dy, half, minx, maxx;
#endif
} span_t;

static void span_of(span_t *s, int w, float x0, float y0, float dx, float dy, float len, float reach, float minx, float maxx)
{
    const float ady = fabsf(dy);
    s->xmin = imax((int)floorf(minx), 0);
    s->xmax = imin((int)ceilf(maxx), w - 1);
    s->steep = ady > 0.5f && ady * 2.0f > fabsf(dx);
    if (!s->steep) return;
#if GFX_SOFT_FLOAT
    const float kf = dx / dy;                        // x a row, under 2 px: steep
    s->k = (int32_t)lroundf(kf * 65536.0f);
    s->c0 = (int32_t)lroundf((x0 - y0 * kf) * 65536.0f);
    s->half = (int32_t)ceilf((reach * len / ady + 2.0f) * 65536.0f);
#else
    s->x0 = x0;
    s->y0 = y0;
    s->dx = dx;
    s->dy = dy;
    s->half = reach * len / ady + 1.0f;
    s->minx = minx;
    s->maxx = maxx;
#endif
}

static inline void span_at(const span_t *s, int y, int *xa, int *xb)
{
    if (!s->steep) { *xa = s->xmin; *xb = s->xmax; return; }
#if GFX_SOFT_FLOAT
    const int32_t xc = s->c0 + y * s->k;            // >> 16 of a negative number rounds down (GCC): the floor
    *xa = imax((int)((xc - s->half) >> 16), s->xmin);
    *xb = imin((int)(-((-(xc + s->half)) >> 16)), s->xmax);
#else
    const float xc = s->x0 + s->dx * (((float)y - s->y0) / s->dy);
    *xa = imax((int)floorf(fmaxf(s->minx, xc - s->half)), 0);
    *xb = imin((int)ceilf(fminf(s->maxx, xc + s->half)), s->xmax);
#endif
}

/* AA line as a capsule: coverage of a pixel = its distance to the segment. along the line and
 * across it are kept in 1/256 px and step by an add a pixel; only the round ends need a root.
 * each row only walks the span the line can reach, else long steep lines would cost the whole
 * bounding box */
GFX_HOT void gfx_line(canvas_t *cv, float x0, float y0, float x1, float y1, float w, uint32_t c, int a)
{
    float hw = w * 0.5f;
    if (w < 1.0f) { a = (int)(a * w); hw = 0.5f; }   // thinner than 1px: draw 1px but fainter
    if (a <= 0) return;
    float reach = hw + 1.0f;
    int ya = (int)floorf(fminf(y0, y1) - reach), yb = (int)ceilf(fmaxf(y0, y1) + reach);
    if (!clip_rows(cv, &ya, &yb)) return;
    float minx = fminf(x0, x1) - reach, maxx = fmaxf(x0, x1) + reach;
    float dx = x1 - x0, dy = y1 - y0;
    float ady = fabsf(dy), len = gfx_sqrt(dx * dx + dy * dy);
    float ux = len > 1e-3f ? dx / len : 1.0f, uy = len > 1e-3f ? dy / len : 0.0f;
    // along(x,y) = (x-x0)*ux + (y-y0)*uy, across = (x-x0)*-uy + (y-y0)*ux. the offsets from the same whole number ways
    // as the steps, so both are naught at the start: from the floats' ways they were off by the rounding times x and y,
    // a pixel or two far out on the glass (x 600 on the 7"), and a curve of short pieces there came out rough
    const int32_t a_x = (int32_t)lroundf(ux * FX), a_y = (int32_t)lroundf(uy * FX);
    const int32_t a_0 = (int32_t)lroundf(-(x0 * (float)a_x + y0 * (float)a_y));
    const int32_t p_x = -a_y, p_y = a_x, p_0 = (int32_t)lroundf(-(x0 * (float)p_x + y0 * (float)p_y));
    const int32_t L = (int32_t)lroundf(len * FX), edge = (int32_t)lroundf((hw + 0.5f) * FX);
    span_t sp;
    span_of(&sp, cv->w, x0, y0, dx, dy, len, reach, minx, maxx);   // steep: only round where it crosses a row
    (void)ady;
    for (int y = ya; y <= yb; y++) {
        int xa, xb;
        span_at(&sp, y, &xa, &xb);
        uint32_t *row = gfx_row(cv, y);
        int32_t al = a_x * xa + a_y * y + a_0, ac = p_x * xa + p_y * y + p_0;
        for (int x = xa; x <= xb; x++, al += a_x, ac += p_x) {
            int32_t d;
            if (al < 0 || al > L) {                    // past an end: the distance to that end
                uint32_t e = (uint32_t)(al < 0 ? -al : al - L), q = (uint32_t)(ac < 0 ? -ac : ac);
                if (e >= (uint32_t)edge || q >= (uint32_t)edge) continue;   // that far on either axis: no root needed
                d = (int32_t)gfx_isqrt(e * e + q * q);
            } else {
                d = ac < 0 ? -ac : ac;
            }
            int32_t cov = edge - d;
            if (cov <= 0) continue;
            plot(row, x, c, cov >= FX ? a : (a * cov) >> 8);
        }
    }
}

/* the same, the ends cut square: a pixel is the piece's if it falls from its start up to, not on, its end, so
 * the next piece takes over there. no roots at all */
GFX_HOT void gfx_seg(canvas_t *cv, float x0, float y0, float x1, float y1, float w, uint32_t c, int a)
{
    float hw = w * 0.5f;
    if (w < 1.0f) { a = (int)(a * w); hw = 0.5f; }   // thinner than 1px: draw 1px but fainter
    if (a <= 0) return;
    float reach = hw + 1.0f;
    int ya = (int)floorf(fminf(y0, y1) - reach), yb = (int)ceilf(fmaxf(y0, y1) + reach);
    if (!clip_rows(cv, &ya, &yb)) return;
    float dx = x1 - x0, dy = y1 - y0;
    float ady = fabsf(dy), len = gfx_sqrt(dx * dx + dy * dy);
    if (len < 1e-3f) return;
    float minx = fminf(x0, x1) - reach, maxx = fmaxf(x0, x1) + reach;
    float ux = dx / len, uy = dy / len;
    const int32_t a_x = (int32_t)lroundf(ux * FX), a_y = (int32_t)lroundf(uy * FX);   // the offsets as gfx_line's
    const int32_t a_0 = (int32_t)lroundf(-(x0 * (float)a_x + y0 * (float)a_y));
    const int32_t p_x = -a_y, p_y = a_x, p_0 = (int32_t)lroundf(-(x0 * (float)p_x + y0 * (float)p_y));
    const int32_t L = (int32_t)lroundf(len * FX), edge = (int32_t)lroundf((hw + 0.5f) * FX);
    span_t sp;
    span_of(&sp, cv->w, x0, y0, dx, dy, len, reach, minx, maxx);
    (void)ady;
    for (int y = ya; y <= yb; y++) {
        int xa, xb;
        span_at(&sp, y, &xa, &xb);
        uint32_t *row = gfx_row(cv, y);
        int32_t al = a_x * xa + a_y * y + a_0, ac = p_x * xa + p_y * y + p_0;
        for (int x = xa; x <= xb; x++, al += a_x, ac += p_x) {
            if (al < 0 || al >= L) continue;           // before it, or the next piece's
            const int32_t cov = edge - (ac < 0 ? -ac : ac);
            if (cov <= 0) continue;
            plot(row, x, c, cov >= FX ? a : (a * cov) >> 8);
        }
    }
}

/* the passes of a glowing line as one (gfx.h): at each 1/16 px step out from the middle, what each pass would cover
 * there as gfx_line covers it, the passes of one colour laid one over another, then the hot ones over them */
GFX_HOT void gfx_halo(gfx_halo_t *H, int np, const float *w, const int *a, int hot)
{
    int32_t edge[GFX_HALO_PASSES], al[GFX_HALO_PASSES], far_c = 0, far_h = 0;
    if (np > GFX_HALO_PASSES) np = GFX_HALO_PASSES;
    for (int q = 0; q < np; q++) {
        const float pw = w[q];
        float hw = pw * 0.5f;
        int aq = a[q] > 255 ? 255 : a[q];
        if (pw < 1.0f) { aq = (int)(aq * pw); hw = 0.5f; }   // thinner than 1px: 1px but fainter, as gfx_line
        al[q] = aq > 0 ? aq : 0;
        edge[q] = (int32_t)lroundf((hw + 0.5f) * FX);
        if (al[q] && q < hot && edge[q] > far_c) far_c = edge[q];
        if (al[q] && q >= hot && edge[q] > far_h) far_h = edge[q];
    }
    H->nc = imin((far_c + 15) >> 4, GFX_HALO_N);
    H->nh = imin((far_h + 15) >> 4, GFX_HALO_N);
    H->n = imax(H->nc, H->nh);
    for (int i = 0; i < H->n; i++) {
        const int32_t d = i * 16 + 8;                  // the step's middle, 1/256 px
        uint32_t tc = 256, th = 256;                   // what the passes let through of what lay under them
        for (int q = 0; q < np; q++) {
            const int32_t cov = edge[q] - d;
            if (cov <= 0 || !al[q]) continue;
            const uint32_t k = cov >= FX ? (uint32_t)al[q] : (uint32_t)(al[q] * cov) >> 8;
            if (q >= hot) th = (th * (256 - k)) >> 8;
            else tc = (tc * (256 - k)) >> 8;
        }
        H->c[i] = (uint8_t)(tc ? 256 - tc : 255);
        H->h[i] = (uint8_t)(th ? 256 - th : 255);
    }
}

GFX_HOT void gfx_seg_halo(canvas_t *cv, float x0, float y0, float x1, float y1, const gfx_halo_t *H, uint32_t c, uint32_t hot,
                           int round, int part, const float *cut)
{
    const int n = part == 1 ? H->nc : part == 2 ? H->nh : H->n;
    if (n <= 0) return;
    const int32_t edge = (int32_t)n << 4;              // where the halo ends, 1/256 px
    const float reach = (float)n / 16.0f + 0.5f;
    const float dx = x1 - x0, dy = y1 - y0, ady = fabsf(dy), len = gfx_sqrt(dx * dx + dy * dy);
    if (!round && len < 1e-3f) return;
    const float ux = len > 1e-3f ? dx / len : 1.0f, uy = len > 1e-3f ? dy / len : 0.0f;
    /* the ends' cuts: square, or slanted (cut). a slanted cut takes in, on the outside of a bend, a wedge as wide
     * as the halo is far out times the slant: the rows and columns walked reach that much further */
    float c0x = ux, c0y = uy, c1x = ux, c1y = uy, more = 0.0f;
    if (!round && cut) {
        c0x = cut[0]; c0y = cut[1]; c1x = cut[2]; c1y = cut[3];
        const float d0 = c0x * ux + c0y * uy, d1 = c1x * ux + c1y * uy;   // the cos of each slant
        if (d0 < 0.3f || d1 < 0.3f) { c0x = c1x = ux; c0y = c1y = uy; }    // a sharp turn: square, no long spikes
        else {
            // a joint all but straight: the cos may round to a hair over 1, and a root of less than nothing is no number
            const float t0 = sqrtf(fmaxf(0.0f, 1.0f - d0 * d0)) / d0, t1 = sqrtf(fmaxf(0.0f, 1.0f - d1 * d1)) / d1;
            more = reach * (t0 > t1 ? t0 : t1);
        }
    }
    int ya = (int)floorf(fminf(y0, y1) - reach - more), yb = (int)ceilf(fmaxf(y0, y1) + reach + more);
    if (!clip_rows(cv, &ya, &yb)) return;
    const float minx = fminf(x0, x1) - reach - more, maxx = fmaxf(x0, x1) + reach + more;
    const int32_t a_x = (int32_t)lroundf(ux * FX), a_y = (int32_t)lroundf(uy * FX);   // the offsets as gfx_line's
    const int32_t a_0 = (int32_t)lroundf(-(x0 * (float)a_x + y0 * (float)a_y));
    const int32_t p_x = -a_y, p_y = a_x, p_0 = (int32_t)lroundf(-(x0 * (float)p_x + y0 * (float)p_y));
    const int32_t L = (int32_t)lroundf(len * FX);
    // past the start's cut, and short of the end's: how far a pixel is along each cut's vector, from its end
    const int32_t s_x = (int32_t)lroundf(c0x * FX), s_y = (int32_t)lroundf(c0y * FX), s_0 = (int32_t)lroundf(-(x0 * (float)s_x + y0 * (float)s_y));
    const int32_t e_x = (int32_t)lroundf(c1x * FX), e_y = (int32_t)lroundf(c1y * FX), e_0 = (int32_t)lroundf(-(x1 * (float)e_x + y1 * (float)e_y));
    const uint8_t *hc = part & 1 ? H->c : NULL, *hh = part & 2 ? H->h : NULL;
    span_t sp;
    span_of(&sp, cv->w, x0, y0, dx, dy, len, reach + more, minx, maxx);   // steep: only round where it crosses a row
    (void)ady;
    for (int y = ya; y <= yb; y++) {
        int xa, xb;
        span_at(&sp, y, &xa, &xb);
        uint32_t *row = gfx_row(cv, y);
        int32_t al = a_x * xa + a_y * y + a_0, ac = p_x * xa + p_y * y + p_0;
        int32_t as = s_x * xa + s_y * y + s_0, ae = e_x * xa + e_y * y + e_0;
        for (int x = xa; x <= xb; x++, al += a_x, ac += p_x, as += s_x, ae += e_x) {
            int32_t d;
            if (!round) {
                if (as < 0 || ae >= 0) continue;       // before it, or the next piece's
                d = ac < 0 ? -ac : ac;
            } else if (al < 0 || al >= L) {
                const uint32_t e = (uint32_t)(al < 0 ? -al : al - L), q = (uint32_t)(ac < 0 ? -ac : ac);
                if (e >= (uint32_t)edge || q >= (uint32_t)edge) continue;
                d = (int32_t)gfx_isqrt(e * e + q * q);
            } else {
                d = ac < 0 ? -ac : ac;
            }
            const int i = d >> 4;
            if (i >= n) continue;
            if (hc && hc[i]) plot(row, x, c, hc[i]);
            if (hh && hh[i]) plot(row, x, hot, hh[i]);
        }
    }
}

GFX_HOT void gfx_ring_halo(canvas_t *cv, float cx, float cy, float r, const gfx_halo_t *H, uint32_t c, uint32_t hot)
{
    if (H->n <= 0) return;
    const float out = (float)H->n / 16.0f, ro = r + out + 1.0f, ri = r - out - 1.0f;
    int ya = (int)floorf(cy - ro), yb = (int)ceilf(cy + ro);
    if (!clip_rows(cv, &ya, &yb)) return;
#if GFX_SOFT_FLOAT
    /* the C3: in whole numbers, 1/64 px. a pixel's step out from the ring, 1/16 px, is |d - r| / 4, d the whole number
     * root of its distance squared: under n inside the circle out to r + 4n and outside the one in to r - 4n + 1. a
     * float root and the sums round it a pixel were most of a dial's frame. past 500 px the squares outgrow 32 bits */
    if (r + out < 500.0f) {
        const int32_t cx64 = (int32_t)lroundf(cx * 64.0f), cy64 = (int32_t)lroundf(cy * 64.0f), r64 = (int32_t)lroundf(r * 64.0f);
        const int32_t n = H->n, out64 = r64 + 4 * n, in64 = r64 - 4 * n + 1;
        const int32_t out2 = out64 * out64, in2 = in64 > 0 ? in64 * in64 : 0;
        for (int y = ya; y <= yb; y++) {
            const int32_t dy = y * 64 - cy64, dy2 = dy * dy;
            if (dy2 >= out2) continue;
            const int32_t xo = (int32_t)gfx_isqrt((uint32_t)(out2 - dy2));                     // past it, no step under n
            const int32_t hole = dy2 < in2 ? (int32_t)gfx_isqrt((uint32_t)(in2 - 1 - dy2)) : -1;   // in it, none either
            const int xa = imax((cx64 - xo) >> 6, 0), xb = imin((cx64 + xo + 63) >> 6, cv->w - 1);
            uint32_t *row = gfx_row(cv, y);
            for (int x = xa; x <= xb; x++) {
                const int32_t dx = x * 64 - cx64;
                if (dx > -hole && dx < hole) {       // over the hole inside, as gfx_ring
                    x = (cx64 + hole) >> 6;
                    continue;
                }
                const int32_t d2 = dx * dx + dy2;
                if (d2 >= out2 || d2 < in2) continue;
                const int32_t d = (int32_t)gfx_isqrt((uint32_t)d2) - r64, i = (d < 0 ? -d : d) >> 2;
                if (i >= n) continue;
                if (H->c[i]) plot(row, x, c, H->c[i]);
                if (H->h[i]) plot(row, x, hot, H->h[i]);
            }
        }
        return;
    }
#endif
    for (int y = ya; y <= yb; y++) {
        const float dy = (float)y - cy;
        if (fabsf(dy) > ro) continue;
        const float xo = gfx_sqrt(ro * ro - dy * dy);
        const float xi = (ri > 0.0f && fabsf(dy) < ri) ? gfx_sqrt(ri * ri - dy * dy) : -1.0f;
        const int xa = imax((int)floorf(cx - xo), 0), xb = imin((int)ceilf(cx + xo), cv->w - 1);
        uint32_t *row = gfx_row(cv, y);
        for (int x = xa; x <= xb; x++) {
            const float dx = (float)x - cx;
            if (xi > 0.0f && fabsf(dx) < xi - 1.0f) {     // over the hole inside, as gfx_ring
                x = (int)floorf(cx + xi - 1.0f);
                continue;
            }
            const int i = (int)(fabsf(gfx_sqrt(dx * dx + dy * dy) - r) * 16.0f);
            if (i >= H->n) continue;
            if (H->c[i]) plot(row, x, c, H->c[i]);
            if (H->h[i]) plot(row, x, hot, H->h[i]);
        }
    }
}

// a soft dot at a sub-pixel spot, shared out over the 2x2 pixels round it: a trail's point
GFX_HOT void gfx_dot(canvas_t *cv, float x, float y, uint32_t c, int a)
{
    int fx = (int)lroundf(x * 16.0f) - 8, fy = (int)lroundf(y * 16.0f) - 8;   // the dot's centre is a pixel's centre
    int ix = fx >> 4, iy = fy >> 4, wx = fx & 15, wy = fy & 15;
    for (int j = 0; j < 2; j++) {
        uint32_t *row = gfx_row(cv, iy + j);
        if (!row) continue;
        int ay = j ? wy : 16 - wy;
        for (int i = 0; i < 2; i++) {
            int px = ix + i;
            if (px < 0 || px >= cv->w) continue;
            int k = a * ay * (i ? wx : 16 - wx) >> 8;
            if (k > 0) plot(row, px, c, k);
        }
    }
}

GFX_HOT void gfx_ring(canvas_t *cv, float cx, float cy, float r, float w, uint32_t c, int a)
{
    float hw = w * 0.5f;
    if (w < 1.0f) { a = (int)(a * w); hw = 0.5f; }
    float ro = r + hw + 1.0f, ri = r - hw - 1.0f;
    int ya = (int)floorf(cy - ro), yb = (int)ceilf(cy + ro);
    if (!clip_rows(cv, &ya, &yb)) return;
#if GFX_SOFT_FLOAT
    /* the C3: in whole numbers, 1/64 px, as gfx_ring_halo. the coverage hw + 0.5 - |d - r| is some only between the
     * circles r - e and r + e, e = hw + 0.5 */
    if (ro < 500.0f) {
        const int32_t cx64 = (int32_t)lroundf(cx * 64.0f), cy64 = (int32_t)lroundf(cy * 64.0f), r64 = (int32_t)lroundf(r * 64.0f);
        const int32_t e64 = (int32_t)lroundf((hw + 0.5f) * 64.0f), out64 = r64 + e64, in64 = r64 - e64;
        const int32_t out2 = out64 * out64, in2 = in64 > 0 ? in64 * in64 : 0;
        for (int y = ya; y <= yb; y++) {
            const int32_t dy = y * 64 - cy64, dy2 = dy * dy;
            if (dy2 >= out2) continue;
            const int32_t xo = (int32_t)gfx_isqrt((uint32_t)(out2 - dy2));
            const int32_t hole = dy2 < in2 ? (int32_t)gfx_isqrt((uint32_t)(in2 - dy2)) : -1;
            const int xa = imax((cx64 - xo) >> 6, 0), xb = imin((cx64 + xo + 63) >> 6, cv->w - 1);
            uint32_t *row = gfx_row(cv, y);
            for (int x = xa; x <= xb; x++) {
                const int32_t dx = x * 64 - cx64;
                if (dx > -hole && dx < hole) {       // over the hole inside
                    x = (cx64 + hole) >> 6;
                    continue;
                }
                const int32_t d2 = dx * dx + dy2;
                if (d2 >= out2 || d2 <= in2) continue;
                const int32_t d = (int32_t)gfx_isqrt((uint32_t)d2) - r64, cov = e64 - (d < 0 ? -d : d);
                if (cov <= 0) continue;
                plot(row, x, c, cov >= 64 ? a : (a * cov) >> 6);
            }
        }
        return;
    }
#endif
    for (int y = ya; y <= yb; y++) {
        float dy = (float)y - cy;
        if (fabsf(dy) > ro) continue;
        float xo = gfx_sqrt(ro * ro - dy * dy);
        float xi = (ri > 0.0f && fabsf(dy) < ri) ? gfx_sqrt(ri * ri - dy * dy) : -1.0f;
        int xa = imax((int)floorf(cx - xo), 0), xb = imin((int)ceilf(cx + xo), cv->w - 1);
        uint32_t *row = gfx_row(cv, y);
        for (int x = xa; x <= xb; x++) {
            float dx = (float)x - cx;
            if (xi > 0.0f && fabsf(dx) < xi - 1.0f) {     // hack: jump over the hole inside
                x = (int)floorf(cx + xi - 1.0f);
                continue;
            }
            float d = gfx_sqrt(dx * dx + dy * dy);
            float cov = hw + 0.5f - fabsf(d - r);
            if (cov <= 0.0f) continue;
            if (cov > 1.0f) cov = 1.0f;
            plot(row, x, c, (int)(a * cov));
        }
    }
}

GFX_HOT void gfx_disc(canvas_t *cv, float cx, float cy, float r, uint32_t c, int a)
{
    float ro = r + 1.0f;
    int ya = (int)floorf(cy - ro), yb = (int)ceilf(cy + ro);
    if (!clip_rows(cv, &ya, &yb)) return;
#if GFX_SOFT_FLOAT
    /* the C3: in whole numbers, 1/16 px, as the glow. the coverage r + 0.5 - d is whole inside r - 0.5
     * and none outside r + 0.5, which squares tell apart; only the pixels of the edge take a root.
     * a float a pixel there made the clouds of the WEATHER look half its frame */
    const int32_t cx16 = (int32_t)lroundf(cx * 16.0f), cy16 = (int32_t)lroundf(cy * 16.0f), r16 = (int32_t)lroundf(r * 16.0f);
    const int32_t out = r16 + 8, in = r16 - 8, out2 = out * out, in2 = in > 0 ? in * in : -1;
    if (out <= 0) return;                              // under -0.5 px: nothing, as the floats find
    const int xa = imax((int)floorf(cx - ro), 0), xb = imin((int)ceilf(cx + ro), cv->w - 1);
    for (int y = ya; y <= yb; y++) {
        const int32_t dy = y * 16 - cy16, dy2 = dy * dy;
        if (dy2 >= out2) continue;
        uint32_t *row = gfx_row(cv, y);
        for (int x = xa; x <= xb; x++) {
            const int32_t dx = x * 16 - cx16, d2 = dx * dx + dy2;
            if (d2 >= out2) continue;
            if (d2 <= in2) { plot(row, x, c, a); continue; }
            const int32_t cov = out - (int32_t)gfx_isqrt((uint32_t)d2);   // 1 .. 16
            plot(row, x, c, cov >= 16 ? a : (a * cov) >> 4);
        }
    }
#else
    for (int y = ya; y <= yb; y++) {
        float dy = (float)y - cy;
        int xa = imax((int)floorf(cx - ro), 0), xb = imin((int)ceilf(cx + ro), cv->w - 1);
        uint32_t *row = gfx_row(cv, y);
        for (int x = xa; x <= xb; x++) {
            float dx = (float)x - cx;
            float cov = r + 0.5f - gfx_sqrt(dx * dx + dy * dy);
            if (cov <= 0.0f) continue;
            if (cov > 1.0f) cov = 1.0f;
            plot(row, x, c, (int)(a * cov));
        }
    }
#endif
}

// soft additive glow, (1 - d^2/r^2)^2 so no sqrt needed. in 1/16 px, whole numbers
GFX_HOT void gfx_glow(canvas_t *cv, float cx, float cy, float r, uint32_t c, int a)
{
    if (a <= 0 || r <= 0.5f) return;
    int ya = (int)floorf(cy - r), yb = (int)ceilf(cy + r);
    if (!clip_rows(cv, &ya, &yb)) return;
    const int32_t cx16 = (int32_t)lroundf(cx * 16.0f), cy16 = (int32_t)lroundf(cy * 16.0f);
    const int32_t r16 = (int32_t)lroundf(r * 16.0f), r2 = r16 * r16;
    const int32_t inv = (256 << 16) / r2;              // d2 * inv >> 16 = 256 d2 / r2
    int xa = imax((int)floorf(cx - r), 0), xb = imin((int)ceilf(cx + r), cv->w - 1);
    for (int y = ya; y <= yb; y++) {
        int32_t dy = y * 16 - cy16, dy2 = dy * dy;
        if (dy2 >= r2) continue;
        uint32_t *row = gfx_row(cv, y);
        for (int x = xa; x <= xb; x++) {
            int32_t dx = x * 16 - cx16, d2 = dx * dx + dy2;
            if (d2 >= r2) continue;
            int32_t f = 256 - ((d2 * inv) >> 16);
            int32_t k = (a * ((f * f) >> 8)) >> 8;
            if (k > 0) row[x] = gfx_add(row[x], gfx_scale(c, (uint32_t)(k > 256 ? 256 : k)));
        }
    }
}

// whole-number division rounded down, and up, whatever the signs
static inline int32_t div_floor(int32_t p, int32_t q) { const int32_t r = p / q; return (p % q != 0 && (p < 0) != (q < 0)) ? r - 1 : r; }
static inline int32_t div_ceil(int32_t p, int32_t q) { const int32_t r = p / q; return (p % q != 0 && (p < 0) == (q < 0)) ? r + 1 : r; }

// a pixel at a convex shape's edge: its coverage by the nearest edge, and every edge stepped on to the next pixel
static inline void convex_px(uint32_t *row, int x, int32_t *e, const int32_t *ex, int n, uint32_t c, int a)
{
    int32_t m = e[0];
    e[0] += ex[0];
    for (int i = 1; i < n; i++) {
        if (e[i] < m) m = e[i];
        e[i] += ex[i];
    }
    const int32_t cov = m + FX / 2;
    if (cov > 0) plot(row, x, c, cov >= FX ? a : (a * cov) >> 8);
}

/* convex shape, anti-aliased: the coverage of a pixel is its distance to the nearest edge. the
 * edges are set up once in floats, then each is a value in 1/256 px that steps by an add a pixel.
 * inside, where every edge is half a pixel off or more, a pixel is covered whole: there a row is
 * filled without the edges looked at (a tile's glass is most of it inside) */
GFX_HOT static void convex(canvas_t *cv, const float *xy, int n, uint32_t c, int a)
{
    float area = 0;
    for (int i = 0; i < n; i++) {
        int j = (i + 1) % n;
        area += xy[2 * i] * xy[2 * j + 1] - xy[2 * j] * xy[2 * i + 1];
    }
    if (fabsf(area) < 1e-3f) return;
    float sgn = area > 0 ? 1.0f : -1.0f, minx = 1e9f, maxx = -1e9f, miny = 1e9f, maxy = -1e9f;
    for (int i = 0; i < n; i++) {
        minx = fminf(minx, xy[2 * i]); maxx = fmaxf(maxx, xy[2 * i]);
        miny = fminf(miny, xy[2 * i + 1]); maxy = fmaxf(maxy, xy[2 * i + 1]);
    }
    /* the edges are counted from the shape's own corner (ox, oy), not the screen's: a slope rounded to 1/FX is off by
     * up to half of that a pixel, and so many pixels from where it is counted. from the screen's corner that was a pixel
     * and a half at the 7"'s right edge, a gear's tooth come off its body there with the ground in the gap */
    const int ox = (int)floorf(minx), oy = (int)floorf(miny);
    int32_t ex[12], ey[12], e0[12];                    // inside when ex*(x - ox) + ey*(y - oy) + e0 >= 0
    for (int i = 0; i < n; i++) {
        int j = (i + 1) % n;
        float x0 = xy[2 * i] - (float)ox, y0 = xy[2 * i + 1] - (float)oy, x1 = xy[2 * j] - (float)ox, y1 = xy[2 * j + 1] - (float)oy;
        float vx = x1 - x0, vy = y1 - y0, l = gfx_sqrt(vx * vx + vy * vy);
        if (l < 1e-4f) l = 1e-4f;
        float nx = -vy / l * sgn, ny = vx / l * sgn;
        ex[i] = (int32_t)lroundf(nx * FX);
        ey[i] = (int32_t)lroundf(ny * FX);
        e0[i] = (int32_t)lroundf(-(nx * x0 + ny * y0) * FX);
    }
    int ya = (int)floorf(miny) - 1, yb = (int)ceilf(maxy) + 1;
    if (!clip_rows(cv, &ya, &yb)) return;
    int xa = imax((int)floorf(minx) - 1, 0), xb = imin((int)ceilf(maxx) + 1, cv->w - 1);
    for (int y = ya; y <= yb; y++) {
        uint32_t *row = gfx_row(cv, y);
        const int32_t ry = y - oy;
        /* where on this row every edge leaves some coverage: edge i needs ex*x + c > -FX/2. a turned
         * thin part fills a few pixels of its box a row, the rest is not walked. each division rounds
         * the way that widens the span (near the shape's corner its quotients go either side of 0) */
        int sa = xa, sb = xb;
        for (int i = 0; i < n && sa <= sb; i++) {
            int32_t need = -FX / 2 + 1 - (ey[i] * ry + e0[i]);
            if (ex[i] > 0) sa = imax(sa, ox + div_floor(need, ex[i]));
            else if (ex[i] < 0) sb = imin(sb, ox + div_ceil(need, ex[i]));
            else if (need > 0) sb = sa - 1;
        }
        if (sa > sb) continue;
        int ia = sa, ib = sb;                          // the inside: every edge FX / 2 off or more
        for (int i = 0; i < n && ia <= ib; i++) {
            const int32_t need = FX / 2 - (ey[i] * ry + e0[i]);
            if (ex[i] > 0) ia = imax(ia, ox + div_ceil(need, ex[i]));
            else if (ex[i] < 0) ib = imin(ib, ox + div_floor(need, ex[i]));
            else if (need > 0) ib = ia - 1;
        }
        int32_t e[12];
        for (int i = 0; i < n; i++) e[i] = ex[i] * (sa - ox) + ey[i] * ry + e0[i];
        int x = sa;
        for (; x <= sb && x < ia; x++) convex_px(row, x, e, ex, n, c, a);
        if (x <= ib) {
            for (; x <= ib; x++) plot(row, x, c, a);
            for (int i = 0; i < n; i++) e[i] = ex[i] * (x - ox) + ey[i] * ry + e0[i];
        }
        for (; x <= sb; x++) convex_px(row, x, e, ex, n, c, a);
    }
}

GFX_HOT void gfx_tri(canvas_t *cv, float x0, float y0, float x1, float y1, float x2, float y2,
             uint32_t c, int a)
{
    const float xy[6] = { x0, y0, x1, y1, x2, y2 };
    convex(cv, xy, 3, c, a);
}

void gfx_arc(canvas_t *cv, float cx, float cy, float r, float deg0, float deg1, float w,
             uint32_t c, int a)
{
    if (!gfx_touches(cv, (int)(cy - r - w - 1), (int)(cy + r + w + 1))) return;
    float span = deg1 - deg0;
    int n = (int)ceilf(fabsf(span) / 4.0f);   // one segment per 4 degrees
    if (n < 1) n = 1;
    float k = 3.14159265f / 180.0f;
    /* the arc's own rows, its ends and its top or bottom where it passes them: a strip it misses is left before its
     * sines, two a piece (a dial's step and its corners, on every strip of the dial, were a tenth of the C3's frame) */
    const float c0 = cosf(deg0 * k), y1 = cy - r * cosf(deg1 * k), lo = fminf(deg0, deg1), hi = fmaxf(deg0, deg1);
    float top = fminf(cy - r * c0, y1), bot = fmaxf(cy - r * c0, y1);
    if (ceilf(lo / 360.0f) * 360.0f <= hi) top = cy - r;   // passes 0, up
    if (ceilf((lo - 180.0f) / 360.0f) * 360.0f + 180.0f <= hi) bot = cy + r;   // passes 180, down
    if (!gfx_touches(cv, (int)(top - w - 2), (int)(bot + w + 2))) return;
    float px = cx + r * sinf(deg0 * k), py = cy - r * c0;
    for (int i = 1; i <= n; i++) {
        float d = (deg0 + span * (float)i / (float)n) * k;
        float qx = cx + r * sinf(d), qy = cy - r * cosf(d);
        if (gfx_touches(cv, (int)(fminf(py, qy) - w - 2), (int)(fmaxf(py, qy) + w + 2))) gfx_line(cv, px, py, qx, qy, w, c, a);
        px = qx; py = qy;
    }
}

/* 4x4 ordered (bayer) dither 888 -> 565, then byte swap to big endian so DMA can send the buffer
 * as is. the RGB bus reads a frame in the chip's own order: no swap */
GFX_HOT void gfx_pack565(const canvas_t *cv, uint16_t *out, int swap)
{
    /* NOTE: tried three lookup tables instead of this math, it was slower on the
     * board (10.8 ms a frame vs 9.7). dont go back to tables */
    static const GFX_DATA uint8_t bayer[4][4] = {
        { 0, 8, 2, 10 }, { 12, 4, 14, 6 }, { 3, 11, 1, 9 }, { 15, 7, 13, 5 }
    };
    for (int r = 0; r < cv->h; r++) {
        const uint32_t *row = cv->px + r * cv->w;
        const uint8_t *bm = bayer[(cv->y0 + r) & 3];
        uint16_t *o = out + r * cv->w;
        for (int x = 0; x < cv->w; x++) {
            uint32_t p = row[x];
            unsigned d = bm[x & 3];
            unsigned rr = (((p >> 16) & 255) + (d >> 1)) >> 3;
            unsigned gg = (((p >> 8) & 255) + (d >> 2)) >> 2;
            unsigned bb = ((p & 255) + (d >> 1)) >> 3;
            if (rr > 31) rr = 31;
            if (gg > 63) gg = 63;
            if (bb > 31) bb = 31;
            uint16_t v = (uint16_t)((rr << 11) | (gg << 5) | bb);
            o[x] = swap ? (uint16_t)((v >> 8) | (v << 8)) : v;
        }
    }
}

/* convex polygon, any number of corners (up to 12), anti-aliased like gfx_tri: the coverage of
 * a pixel is its distance to the nearest edge. silhouettes are a few of these, overlapping */
GFX_HOT void gfx_poly(canvas_t *cv, const float *xy, int n, uint32_t c, int a)
{
    if (n < 3 || n > 12) return;
    convex(cv, xy, n, c, a);
}

/* --- the annular sector, the stuff the round HUDs are made of: OWLOS Air Quality UI's core/gfx.c (MIT, the
 * same author), the canvas's own width for the build's, its sines from sinf: no table, as it needs few --- */

void gfx_sincos(float deg, float *s, float *c)
{
    const float r = deg * (3.14159265f / 180.0f);
    *s = sinf(r);
    *c = cosf(r);
}

// angle of (dx, dy) in degrees, 0 = up, clockwise, 0..360. polynomial atan, ~0.01 degree
static inline float deg_of(float dx, float dy)
{
    float x = -dy, y = dx;                                   // atan2(y, x) measured from up
    float ax = fabsf(x), ay = fabsf(y);
    float mx = ax > ay ? ax : ay, mn = ax > ay ? ay : ax;
    if (mx < 1e-6f) return 0.0f;
    float t = mn / mx, s = t * t;
    float r = ((-0.0464964749f * s + 0.15931422f) * s - 0.327622764f) * s * t + t;
    if (ay > ax) r = 1.57079637f - r;
    if (x < 0.0f) r = 3.14159274f - r;
    if (y < 0.0f) r = -r;
    float d = r * 57.2957795f;
    return d < 0.0f ? d + 360.0f : d;
}

GFX_HOT void gfx_sector(canvas_t *cv, float cx, float cy, float r0, float r1, float d0, float d1,
                        uint32_t c, int a, const sector_fx_t *fx)
{
    if (a <= 0 || r1 <= 0.0f) return;
    if (r0 < 0.0f) r0 = 0.0f;
    float span = d1 - d0;
    if (span <= 0.0f) return;
    int full = span >= 360.0f;
    d0 = fmodf(d0, 360.0f);
    if (d0 < 0.0f) d0 += 360.0f;
    const float ro = r1 + 1.0f, ri = r0 - 1.0f;
    const float k = 3.14159265f / 180.0f;
    if (!gfx_touches(cv, (int)floorf(cy - ro) - 1, (int)ceilf(cy + ro) + 1)) return;
    /* only the box the arc can be in: its two ends at both radii, and the four compass points
     * that lie inside its span. a short arc on a big ring is then a few rows, not the ring.
     * half a circle or more covers most of the ring's box anyway: not worth the sums */
    float bx0 = cx - ro, bx1 = cx + ro, by0 = cy - ro, by1 = cy + ro;
    if (!full && span < 180.0f) {
        float s0, c0, s1, c1;
        gfx_sincos(d0, &s0, &c0);
        gfx_sincos(d0 + span, &s1, &c1);
        float px[4] = { s0 * ro, s1 * ro, s0 * ri, s1 * ri };
        float py[4] = { -c0 * ro, -c1 * ro, -c0 * ri, -c1 * ri };
        float mnx = 0, mxx = 0, mny = 0, mxy = 0;
        for (int i = 0; i < 4; i++) {
            if (i == 0 || px[i] < mnx) mnx = px[i];
            if (i == 0 || px[i] > mxx) mxx = px[i];
            if (i == 0 || py[i] < mny) mny = py[i];
            if (i == 0 || py[i] > mxy) mxy = py[i];
        }
        for (int q = 0; q < 4; q++) {                            // 0 up, 90 right, 180 down, 270 left
            float rel = (float)(q * 90) - d0;
            if (rel < 0.0f) rel += 360.0f;
            if (rel > span) continue;
            if (q == 0) mny = -ro;
            if (q == 1) mxx = ro;
            if (q == 2) mxy = ro;
            if (q == 3) mnx = -ro;
        }
        bx0 = cx + mnx - 1.0f; bx1 = cx + mxx + 1.0f; by0 = cy + mny - 1.0f; by1 = cy + mxy + 1.0f;
    }
    int ya = (int)floorf(by0), yb = (int)ceilf(by1);
    if (!clip_rows(cv, &ya, &yb)) return;
    const float fade = fx ? fx->fade : 0.0f;
    const int add = fx && fx->add, dashes = fx ? fx->dashes : 0;
    const float dash_deg = dashes > 0 ? 360.0f / (float)dashes : 0.0f;
    const float glint_w = fx ? fx->glint_w : 0.0f;
    const int need_ang = !full || fade != 0.0f || dashes > 0 || glint_w > 0.0f;
    const int bxa = imax((int)floorf(bx0), 0), bxb = imin((int)ceilf(bx1), cv->w - 1);
    for (int y = ya; y <= yb; y++) {
        float dy = (float)y - cy;
        if (fabsf(dy) > ro) continue;
        float xo = gfx_sqrt(ro * ro - dy * dy);
        float xi = (ri > 0.0f && fabsf(dy) < ri) ? gfx_sqrt(ri * ri - dy * dy) : -1.0f;
        int xa = imax(imax((int)floorf(cx - xo), 0), bxa), xb = imin(imin((int)ceilf(cx + xo), cv->w - 1), bxb);
        uint32_t *row = gfx_row(cv, y);
        for (int x = xa; x <= xb; x++) {
            float dx = (float)x - cx;
            if (xi > 1.0f && fabsf(dx) < xi - 1.0f) {           // jump over the hole inside
                x = (int)floorf(cx + xi - 1.0f);
                continue;
            }
            float d = gfx_sqrt(dx * dx + dy * dy);
            float cov = d - r0 + 0.5f;                           // radial edges
            float c2 = r1 + 0.5f - d;
            if (c2 < cov) cov = c2;
            if (cov <= 0.0f) continue;
            if (cov > 1.0f) cov = 1.0f;
            float ang = 0.0f, t = 0.0f;
            if (need_ang) {                                      // a plain full ring needs no angle at all
                ang = deg_of(dx, dy);
                float rel = ang - d0;
                if (rel < 0.0f) rel += 360.0f;
                if (!full) {                                     // angular edges, in pixels along the circle
                    float px_per_deg = d * k;
                    if (rel > span) {
                        float out = rel - span, before = 360.0f - rel;
                        float dist = (out < before ? out : before) * px_per_deg;
                        if (dist >= 0.5f) continue;
                        cov *= 0.5f - dist;
                        t = out < before ? 1.0f : 0.0f;
                    } else {
                        float in = rel < span - rel ? rel : span - rel;
                        float e = in * px_per_deg + 0.5f;
                        if (e < 1.0f) cov *= e;
                        t = rel / span;
                    }
                } else {
                    t = rel / 360.0f;
                }
            }
            float al = (float)a * cov;
            if (fade > 0.0f) al *= 1.0f - fade + fade * t;
            else if (fade < 0.0f) al *= 1.0f + fade * t;              // the other way: bright at d0
            if (dashes > 0) {                                    // dashes with soft ends
                float p = fmodf(ang - fx->phase + 3600.0f, dash_deg) / dash_deg;
                float on = fx->duty;
                float e = (p < on ? fminf(p, on - p) : -fminf(p - on, 1.0f - p)) * dash_deg * d * k + 0.5f;
                if (e <= 0.0f) continue;
                if (e < 1.0f) al *= e;
            }
            if (glint_w > 0.0f) {
                float g = fabsf(ang - fx->glint);
                if (g > 180.0f) g = 360.0f - g;
                if (g < glint_w) al *= 1.0f + fx->glint_gain * (1.0f - g / glint_w);
            }
            int ai = (int)al;
            if (ai <= 0) continue;
            if (add) row[x] = gfx_add(row[x], gfx_scale(c, (uint32_t)(ai > 256 ? 256 : ai)));
            else plot(row, x, c, ai > 256 ? 256 : ai);
        }
    }
}
