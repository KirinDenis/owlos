#include "hud.h"

#include <math.h>
#include <stddef.h>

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

float hud_deg(float share)
{
    return -135.0f + 270.0f * clampf(share, 0.0f, 1.0f);
}

void hud_bezel(canvas_t *cv, const look_ink *ink, float cx, float cy, float r)
{
    if (ink->mono) {
        gfx_ring(cv, cx, cy, r, 1.0f, ink->prim, 256);
        return;
    }
    gfx_disc(cv, cx, cy, r - 1.0f, ink->glass, 64);                    /* the glass */
    gfx_disc(cv, cx, cy, r * 0.58f, ink->bg0, 70);                     /* darker inside: depth */
    const sector_fx_t glow = { .add = 1 };
    gfx_sector(cv, cx, cy, r + 0.5f, r + 5.0f, 0.0f, 360.0f, ink->prim, 26, &glow);
    gfx_sector(cv, cx, cy, r - 0.8f, r + 0.8f, 0.0f, 360.0f, ink->prim, 150, NULL);
}

void hud_ticks(canvas_t *cv, const look_ink *ink, float cx, float cy, float r, float lo, float hi, float major, int minor)
{
    if (hi <= lo || major <= 0.0f) {
        return;
    }
    /* the marks grow with the ring, as far as a ring of 38 pixels has them and a half again */
    const float k = clampf(r / 38.0f, 0.7f, 1.5f);
    const float step = minor > 0 ? major / (float)(minor + 1) : major;
    const float first = ceilf(lo / step - 1e-4f) * step;
    for (int i = 0; i < 200; i++) {
        const float v = first + step * (float)i;
        if (v > hi + step * 1e-3f) {
            break;
        }
        const float f = (v - lo) / (hi - lo);
        const float rem = fmodf(fabsf(v) + major * 1e-3f, major);
        const bool big = rem < major * 2e-3f;
        float s;
        float c;
        gfx_sincos(hud_deg(f), &s, &c);
        c = -c;
        const float r0 = r - (big ? 7.0f : 4.0f) * k;
        const float r1 = r - 1.5f * k;
        if (ink->mono && !big) {
            continue;
        }
        gfx_line(cv, cx + r0 * s, cy + r0 * c, cx + r1 * s, cy + r1 * c, big ? 1.4f : 1.0f, big ? ink->prim : ink->quiet,
                 ink->mono ? 256 : (big ? 230 : 190));
    }
}

void hud_track(canvas_t *cv, const look_ink *ink, float cx, float cy, float r0, float r1)
{
    if (ink->mono) {
        return;
    }
    gfx_sector(cv, cx, cy, r0, r1, -135.0f, 135.0f, ink->quiet, 60, NULL);
}

void hud_arc(canvas_t *cv, const look_ink *ink, float cx, float cy, float r0, float r1, float f0, float f1, uint32_t col)
{
    float d0 = hud_deg(f0);
    float d1 = hud_deg(f1);
    if (d1 - d0 < 0.5f) {
        d1 = d0 + 0.5f;
    }
    if (ink->mono) {
        gfx_sector(cv, cx, cy, r0, r1, d0, d1, col, 256, NULL);
        return;
    }
    /* the comet: dim at its start, bright at its head, on a glow, with a lit rim outside */
    const sector_fx_t halo = { .fade = 0.9f, .add = 1 };
    const sector_fx_t core = { .fade = 0.7f };
    const sector_fx_t edge = { .fade = 0.95f, .add = 1 };
    gfx_sector(cv, cx, cy, r0 - 4.0f, r1 + 4.0f, d0, d1, col, 46, &halo);
    gfx_sector(cv, cx, cy, r0, r1, d0, d1, col, 235, &core);
    gfx_sector(cv, cx, cy, r1 - 1.6f, r1, d0, d1, ink->focus, 70, &edge);
    float s;
    float c;
    gfx_sincos(d1, &s, &c);
    const float rm = (r0 + r1) * 0.5f;
    const float hx = cx + rm * s;
    const float hy = cy - rm * c;
    gfx_glow(cv, hx, hy, (r1 - r0) * 1.6f + 6.0f, col, 140);
    gfx_disc(cv, hx, hy, (r1 - r0) * 0.32f + 0.8f, ink->focus, 255);
}

float hud_step(float span, int lines)
{
    static const float STEPS[] = { 1.0f, 2.0f, 2.5f, 5.0f };
    if (span <= 0.0f || lines < 1) {
        return 1.0f;
    }
    float ten = powf(10.0f, floorf(log10f(span / (float)lines)));
    for (int round = 0; round < 3; round++) {
        for (int i = 0; i < 4; i++) {
            if (span / (STEPS[i] * ten) <= (float)lines + 1e-3f) {
                return STEPS[i] * ten;
            }
        }
        ten *= 10.0f;
    }
    return ten;
}
