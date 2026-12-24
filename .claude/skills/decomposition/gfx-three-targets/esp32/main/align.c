/* five crosses, the middle reading of each press, and a least squares fit of the six numbers.
 * cut from OWLOS Flight Radar's core/ui.c (MIT) */
#include <math.h>
#include <stdio.h>
#include "align.h"
#include "micro.h"

#define POINTS  5
#define SAMPLES 48

/* the crosses: the corners of a box round the middle, then the middle. on a round screen the box is
 * smaller, its corners have to be on the glass */
static const float SPREAD = GFX_ROUND ? 0.29f : 0.38f;
static const signed char CORNER[POINTS][2] = { { -1, -1 }, { 1, -1 }, { 1, 1 }, { -1, 1 }, { 0, 0 } };

static int      s_active;
static int      s_step;               /* the cross being touched, 0..4 */
static int      s_wait;               /* a finger was down as it started: wait for it to lift */
static int      s_down;
static int      s_failed;             /* the last five did not fit: say so until the next press */
static uint32_t s_since;              /* when this press began */
static int      s_n;
static int16_t  s_sx[SAMPLES], s_sy[SAMPLES];
static float    s_raw[POINTS][2];

static void cross_at(int i, float *x, float *y)
{
    *x = GFX_W * 0.5f + CORNER[i][0] * SPREAD * GFX_W;
    *y = GFX_H * 0.5f + CORNER[i][1] * SPREAD * GFX_H;
}

static int median(const int16_t *v, int n)
{
    int16_t s[SAMPLES];
    for (int i = 0; i < n; i++) {     /* insertion sort, a few dozen numbers */
        int16_t x = v[i];
        int j = i - 1;
        while (j >= 0 && s[j] > x) {
            s[j + 1] = s[j];
            j--;
        }
        s[j + 1] = x;
    }
    return n ? s[n / 2] : 0;
}

/* three equations, three unknowns, Gauss with the biggest pivot. m is 3 rows of 3 and the right side */
static int solve3(float m[3][4], float *x)
{
    for (int c = 0; c < 3; c++) {
        int p = c;
        for (int r = c + 1; r < 3; r++) {
            if (fabsf(m[r][c]) > fabsf(m[p][c])) {
                p = r;
            }
        }
        if (fabsf(m[p][c]) < 1e-6f) {
            return 0;
        }
        if (p != c) {
            for (int j = 0; j < 4; j++) {
                float t = m[c][j];
                m[c][j] = m[p][j];
                m[p][j] = t;
            }
        }
        for (int r = 0; r < 3; r++) {
            if (r != c) {
                float f = m[r][c] / m[c][c];
                for (int j = c; j < 4; j++) {
                    m[r][j] -= f * m[c][j];
                }
            }
        }
    }
    for (int i = 0; i < 3; i++) {
        x[i] = m[i][3] / m[i][i];
    }
    return 1;
}

/* the five readings and the five crosses: the six numbers that fit them best, and how far off the
 * worst cross then lands. one fit for x, one for y, each three numbers */
static int fit(align_t *out, float *worst)
{
    float mx[3][4] = { { 0 } }, my[3][4] = { { 0 } }, X[3], Y[3];
    for (int i = 0; i < POINTS; i++) {
        float px, py;
        cross_at(i, &px, &py);
        float f[3] = { s_raw[i][0], s_raw[i][1], 1.0f };
        for (int r = 0; r < 3; r++) {
            for (int c = 0; c < 3; c++) {
                mx[r][c] += f[r] * f[c];
                my[r][c] += f[r] * f[c];
            }
            mx[r][3] += f[r] * px;
            my[r][3] += f[r] * py;
        }
    }
    if (!solve3(mx, X) || !solve3(my, Y)) {
        return 0;
    }
    *out = (align_t){ X[0], X[1], X[2], Y[0], Y[1], Y[2] };
    *worst = 0.0f;
    for (int i = 0; i < POINTS; i++) {
        float px, py;
        cross_at(i, &px, &py);
        float ex = X[0] * s_raw[i][0] + X[1] * s_raw[i][1] + X[2] - px;
        float ey = Y[0] * s_raw[i][0] + Y[1] * s_raw[i][1] + Y[2] - py;
        float e = sqrtf(ex * ex + ey * ey);
        if (e > *worst) {
            *worst = e;
        }
    }
    return 1;
}

void align_start(void)
{
    s_active = 1;
    s_step = 0;
    s_down = 0;
    s_failed = 0;
    s_wait = 1;
}

int align_active(void)
{
    return s_active;
}

int align_touch(int down, int rx, int ry, uint32_t now, align_t *out)
{
    if (!s_active) {
        return 0;
    }
    if (s_wait) {
        if (!down) {
            s_wait = 0;
        }
        return 0;
    }
    if (down) {
        if (!s_down) {
            s_down = 1;
            s_since = now;
            s_n = 0;
            s_failed = 0;
        }
        if (now - s_since > 120u && s_n < SAMPLES) {   /* the first moment of a press wanders */
            s_sx[s_n] = (int16_t)rx;
            s_sy[s_n] = (int16_t)ry;
            s_n++;
        }
        return 0;
    }
    if (!s_down) {
        return 0;
    }
    s_down = 0;
    if (s_n < 2 || now - s_since < 300u) {             /* a brush, not a press */
        return 0;
    }
    int n = s_n > 4 ? s_n - 2 : s_n;                   /* the finger lifting wanders too */
    s_raw[s_step][0] = (float)median(s_sx, n);
    s_raw[s_step][1] = (float)median(s_sy, n);
    if (++s_step < POINTS) {
        return 0;
    }
    align_t a;
    float worst = 0.0f;
    if (!fit(&a, &worst) || worst > 18.0f * GFX_H / 240.0f) {
        s_failed = 1;                                  /* one press was off: all five again */
        s_step = 0;
        return 0;
    }
    *out = a;
    s_active = 0;
    return 1;
}

static void centred(canvas_t *cv, int y, const char *s, uint32_t c)
{
    micro_text(cv, (GFX_W - micro_width(s, 1)) / 2, y, s, c, 256, 1);
}

void align_strip(canvas_t *cv)
{
    if (!s_active) {
        return;
    }
    gfx_fill(cv, 0, 0, GFX_W, GFX_H, RGB(0, 6, 14), 190);   /* the veil: the scene goes on behind it */
    float x, y;
    cross_at(s_step, &x, &y);
    gfx_glow(cv, x, y, 18.0f, RGB(60, 160, 255), 140);
    gfx_line(cv, x - 12.0f, y, x + 12.0f, y, 1.5f, RGB(255, 255, 255), 256);
    gfx_line(cv, x, y - 12.0f, x, y + 12.0f, 1.5f, RGB(255, 255, 255), 256);
    gfx_ring(cv, x, y, 6.0f, 1.5f, RGB(255, 255, 255), 256);
    char count[24];
    snprintf(count, sizeof count, "%d OF %d", s_step + 1, POINTS);
    const int ty = GFX_H / 2 + 22;                     /* under the middle cross, clear of the others */
    centred(cv, ty, "TOUCH AND HOLD THE CROSS", RGB(230, 240, 255));
    centred(cv, ty + 10, count, RGB(120, 180, 240));
    if (s_failed) {
        centred(cv, GFX_H / 2 - 30, "NOT EVEN: AGAIN FROM THE FIRST", RGB(255, 190, 90));
    }
}

void align_apply(const align_t *a, int rx, int ry, int *x, int *y)
{
    *x = (int)lroundf(a->a * (float)rx + a->b * (float)ry + a->c);
    *y = (int)lroundf(a->d * (float)rx + a->e * (float)ry + a->f);
}

int align_sane(const align_t *a)
{
    const float v[6] = { a->a, a->b, a->c, a->d, a->e, a->f };
    for (int i = 0; i < 6; i++) {
        if (!isfinite(v[i])) {
            return 0;
        }
    }
    /* pixels a step of the chip: about 0.09 on the XPT2046 (4096 steps across), 1 on the CST816 */
    float sx = fabsf(a->a) + fabsf(a->b), sy = fabsf(a->d) + fabsf(a->e);
    return sx > 0.01f && sx < 10.0f && sy > 0.01f && sy < 10.0f && fabsf(a->a * a->e - a->b * a->d) > 1e-5f;
}
