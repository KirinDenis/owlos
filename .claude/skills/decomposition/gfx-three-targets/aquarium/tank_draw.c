/* the aquarium's strips: everything tank.c worked out this frame, drawn back to front.
 * nothing here changes the tank: the strip may be any part of the screen, drawn by either core */
#include <math.h>
#include "scene.h"
#include "micro.h"
#include "tank.h"

static inline float clampf(float v, float lo, float hi)
{
    return v < lo ? lo : v > hi ? hi : v;
}

/* the sand's grain: the same small number for a pixel every time, no generator to step */
static inline int grain(int x, int y)
{
    uint32_t h = (uint32_t)x * 73856093u ^ (uint32_t)y * 19349663u;
    h ^= h >> 13;
    h *= 0x5bd1e995u;
    return (int)((h >> 24) & 31);
}

static void fill_row(uint32_t *row, uint32_t c)
{
    for (int x = 0; x < GFX_W; x++) {
        row[x] = c;
    }
}

/* the lamp's light under a moving surface: soft slanted bands, added, fading with depth */
static void rays(uint32_t *row, int y)
{
    const view_t *v = &g_view;
    const float d = (float)y - WATER_Y, deep = SAND_Y - WATER_Y + 12.0f * SC;
    if (d < 0.0f || d > deep) {
        return;
    }
    const float f = 1.0f - d / deep;
    for (int i = 0; i < 5; i++) {
        const float k = v->ray_k[i] * f * f, c = v->ray_x[i] + d * 0.30f, hw = v->ray_w[i] + d * 0.10f;
        if (k < 2.0f) {
            continue;
        }
        int xa = (int)ceilf(c - hw), xb = (int)floorf(c + hw);
        if (xa < 0) {
            xa = 0;
        }
        if (xb > GFX_W - 1) {
            xb = GFX_W - 1;
        }
        for (int x = xa; x <= xb; x++) {
            float a = k * (1.0f - fabsf((float)x - c) / hw);
            if (a > 0.0f) {
                row[x] = gfx_add(row[x], gfx_scale(RGB(170, 225, 255), (uint32_t)a));
            }
        }
    }
}

/* the background walked by hand, row by row: the lid, the air, the surface, the water, the sand */
static void background(canvas_t *cv)
{
    const view_t *v = &g_view;
    const int s_lo = (int)floorf(v->surf_lo) - 1, s_hi = (int)ceilf(v->surf_hi) + 1;
    const int sand_lo = (int)floorf(v->sand_lo) - 1;
    for (int r = 0; r < cv->h; r++) {
        const int y = cv->y0 + r;
        uint32_t *row = cv->px + r * GFX_W;
        if (y < HOOD_H) {                              /* the lid, its lamp a bright line at its foot */
            uint32_t c = y == 0 ? RGB(78, 84, 96)
                       : y == HOOD_H - 1 ? RGB(255, 246, 222)
                       : gfx_mix(RGB(46, 50, 58), RGB(20, 22, 26), (uint32_t)(y * 256 / HOOD_H));
            fill_row(row, c);
            continue;
        }
        if (y >= BASE_Y) {                             /* the stand */
            fill_row(row, y == BASE_Y ? RGB(72, 76, 84) : gfx_mix(RGB(34, 36, 42), RGB(12, 13, 16), (uint32_t)((y - BASE_Y) * 256 / (GFX_H - BASE_Y))));
            continue;
        }
        /* the air under the lid, lit by the lamp above it */
        const int lit = s_lo > HOOD_H ? 90 - (y - HOOD_H) * 60 / (s_lo - HOOD_H + 1) : 30;
        const uint32_t air = gfx_add(RGB(14, 26, 38), gfx_scale(RGB(110, 112, 100), (uint32_t)(lit > 0 ? lit : 0)));
        const uint32_t wc = v->water[y];
        if (y < s_lo) {
            fill_row(row, air);
            continue;
        }
        if (y <= s_hi) {
            /* the surface: how much of the pixel is under it, then the bright band just below,
             * the light the surface throws back down */
            for (int x = 0; x < GFX_W; x++) {
                float d = (float)y + 0.5f - v->surf[x];
                uint32_t c = gfx_mix(air, wc, (uint32_t)(clampf(d, 0.0f, 1.0f) * 256.0f));
                if (d > -0.5f && d < 3.5f) {
                    float k = d < 0.0f ? (d + 0.5f) * 2.0f : 1.0f - d / 3.5f;
                    c = gfx_add(c, gfx_scale(RGB(150, 210, 230), (uint32_t)(k * 120.0f)));
                }
                row[x] = c;
            }
        } else {
            fill_row(row, wc);
        }
        rays(row, y);
        if (y >= sand_lo) {                            /* the sand, lighter on top, grainy */
            for (int x = 0; x < GFX_W; x++) {
                float d = (float)y + 0.5f - v->sand[x];
                if (d <= 0.0f) {
                    continue;
                }
                uint32_t c = gfx_mix(RGB(212, 186, 136), RGB(132, 106, 72), (uint32_t)clampf(d * 14.0f / SC, 0.0f, 256.0f));
                c = gfx_scale(c, (uint32_t)(226 + grain(x, y)));
                row[x] = d < 1.0f ? gfx_mix(row[x], c, (uint32_t)(d * 256.0f)) : c;
            }
        }
    }
}

static void blades(canvas_t *cv, int layer)
{
    const view_t *v = &g_view;
    for (int i = 0; i < v->nblades; i++) {
        const blade_t *b = &g_blades[i];
        const blade_look_t *l = &v->blade[i];
        if (b->layer != layer || !gfx_touches(cv, (int)l->y0, (int)l->y1)) {
            continue;
        }
        /* behind is hazier, in front darker */
        uint32_t base = b->colour, tip = b->tip;
        const uint32_t haze = v->water[(int)clampf(l->py[BLADE_SEG / 2], 0.0f, GFX_H - 1.0f)];
        if (layer == 0) {
            base = gfx_mix(base, haze, 100);
            tip = gfx_mix(tip, haze, 100);
        } else if (layer == 2) {
            base = gfx_scale(base, 200);
            tip = gfx_scale(tip, 220);
        }
        for (int s = 0; s < BLADE_SEG; s++) {
            uint32_t c = gfx_mix(base, tip, (uint32_t)(s * 256 / BLADE_SEG));
            gfx_line(cv, l->px[s], l->py[s], l->px[s + 1], l->py[s + 1], (l->pw[s] + l->pw[s + 1]) * 0.5f, c, 256);
        }
        if (b->leaf) {                                 /* a leaf's lighter middle vein */
            for (int s = 0; s < BLADE_SEG - 1; s++) {
                gfx_line(cv, l->px[s], l->py[s], l->px[s + 1], l->py[s + 1], 0.7f * SC, tip, 90);
            }
        }
    }
}

/* an oval as a polygon, its bottom cut flat where it sits in the sand */
static void oval(canvas_t *cv, float x, float y, float rx, float ry, float floor_y, int n, uint32_t c, int a)
{
    float xy[24];
    for (int i = 0; i < n; i++) {
        float t = (float)i * 2.0f * PI / (float)n;
        xy[2 * i] = x + rx * cosf(t);
        xy[2 * i + 1] = fminf(y - ry * sinf(t), floor_y);
    }
    gfx_poly(cv, xy, n, c, a);
}

static void stones(canvas_t *cv)
{
    for (int i = 0; i < g_nstones; i++) {
        const stone_t *s = &g_stones[i];
        if (!gfx_touches(cv, (int)(s->y - s->ry - 2.0f), (int)(s->y + s->ry + 2.0f))) {
            continue;
        }
        const float floor_y = s->y + s->ry * 0.15f;
        const int n = s->big ? 12 : 8;
        oval(cv, s->x, s->y, s->rx, s->ry, floor_y, n, s->colour, 256);
        oval(cv, s->x + s->rx * 0.08f, s->y + s->ry * 0.35f, s->rx * 0.92f, s->ry * 0.7f, floor_y, n, gfx_scale(s->colour, 150), 120);
        oval(cv, s->x - s->rx * 0.30f, s->y - s->ry * 0.45f, s->rx * 0.36f, s->ry * 0.24f, 1e9f, 8,
             gfx_add(s->colour, RGB(60, 60, 60)), 110);
    }
    /* the air stone, and the clear tube that feeds it from above */
    const float ax = g_air_x, ay = g_view.sand[(int)ax] - 2.0f * SC;
    /* the rows it may touch: the tube's top end with its width, the stone's flat foot. the PC's halves check caught
     * a range that began below the tube's top at 480x320: the upper half of the first strip left the top out */
    if (gfx_touches(cv, (int)(WATER_Y - 12.0f * SC) - 1, (int)(ay + 3.0f * SC) + 1)) {
        gfx_line(cv, ax + 3.0f * SC, ay - 2.0f * SC, ax + 9.0f * SC, WATER_Y - 10.0f * SC, 1.8f * SC, RGB(210, 236, 246), 60);
        oval(cv, ax, ay, 5.0f * SC, 2.6f * SC, ay + 2.0f * SC, 10, RGB(66, 70, 78), 256);
        gfx_line(cv, ax - 3.5f * SC, ay - 1.6f * SC, ax + 2.0f * SC, ay - 2.0f * SC, 0.8f * SC, RGB(150, 156, 166), 120);
    }
}

static const float SPOTS[][2] = {
    { 0.30f, -0.30f }, { 0.42f, 0.22f }, { 0.55f, -0.22f }, { 0.65f, 0.25f },
    { 0.76f, -0.08f }, { 0.48f, -0.50f }, { 0.36f, 0.42f }, { 0.20f, 0.05f }
};

static void fish(canvas_t *cv, const look_t *o)
{
    if (!gfx_touches(cv, (int)o->y0, (int)o->y1)) {
        return;
    }
    const species_t *sp = &SPECIES[o->kind];
    const float ux = o->upx, uy = o->upy, r3 = o->br[3];

    /* the fins behind the body, see-through */
    if (o->ntail == 6) {
        gfx_poly(cv, o->tail, 6, o->fin, 175);
        const float mx = (o->tail[0] + o->tail[10]) * 0.5f, my = (o->tail[1] + o->tail[11]) * 0.5f;
        for (int k = 1; k <= 4; k++) {                 /* its rays */
            gfx_line(cv, mx, my, o->tail[2 * k], o->tail[2 * k + 1], 0.7f, gfx_add(o->fin, RGB(40, 40, 40)), 70);
        }
    } else {
        gfx_tri(cv, o->tail[0], o->tail[1], o->tail[2], o->tail[3], o->tail[4], o->tail[5], o->fin, 175);
        gfx_tri(cv, o->tail2[0], o->tail2[1], o->tail2[2], o->tail2[3], o->tail2[4], o->tail2[5], o->fin, 175);
    }
    gfx_tri(cv, o->dorsal[0], o->dorsal[1], o->dorsal[2], o->dorsal[3], o->dorsal[4], o->dorsal[5], o->fin, 180);
    gfx_tri(cv, o->anal[0], o->anal[1], o->anal[2], o->anal[3], o->anal[4], o->anal[5], o->fin, 180);

    /* the body: discs along the spine, then a darker back and a lighter belly inside it */
    for (int i = 0; i < SPINE; i++) {
        gfx_disc(cv, o->bx[i], o->by[i], o->br[i], o->body, 256);
    }
    for (int i = 0; i < SPINE - 2; i++) {
        float r = o->br[i];
        gfx_disc(cv, o->bx[i] + ux * 0.42f * r, o->by[i] + uy * 0.42f * r, 0.52f * r, o->back, 150);
    }
    for (int i = 1; i < SPINE - 3; i++) {
        float r = o->br[i];
        gfx_disc(cv, o->bx[i] - ux * 0.40f * r, o->by[i] - uy * 0.40f * r, 0.55f * r, o->belly, 170);
    }

    if (sp->marks & MARK_REAR) {                       /* a neon's red back half */
        for (int i = 5; i < SPINE - 1; i++) {
            float r = o->br[i];
            gfx_disc(cv, o->bx[i] - ux * 0.30f * r, o->by[i] - uy * 0.30f * r, 0.55f * r, o->mark2, 230);
        }
    }
    if (sp->marks & MARK_STRIPE) {                     /* its line, and the light it catches turning */
        const float w = fmaxf(1.0f, r3 * 0.34f);
        for (int i = 1; i < SPINE - 3; i++) {
            float a = o->br[i] * 0.12f, b = o->br[i + 1] * 0.12f;
            gfx_line(cv, o->bx[i] + ux * a, o->by[i] + uy * a, o->bx[i + 1] + ux * b, o->by[i + 1] + uy * b, w, o->mark, 240);
        }
        gfx_glow(cv, o->bx[4], o->by[4], r3 * 2.4f, RGB(0, 90, 140), (int)(30.0f + 80.0f * fabsf(o->facing)));
    }
    if (sp->marks & MARK_BANDS) {                      /* an angelfish's dark bands */
        for (int j = 0; j < sp->bands; j++) {
            float s = 0.20f + 0.50f * (float)j / (float)(sp->bands > 1 ? sp->bands - 1 : 1);
            int i = (int)(s * (SPINE - 1) + 0.5f);
            float r = o->br[i];
            gfx_line(cv, o->bx[i] + ux * 0.95f * r, o->by[i] + uy * 0.95f * r, o->bx[i] - ux * 0.95f * r, o->by[i] - uy * 0.95f * r,
                     fmaxf(1.2f, 0.20f * r3), o->mark, 210);
        }
    }
    if (sp->marks & MARK_SPOTS) {                      /* a corydoras' freckles */
        for (int j = 0; j < (int)(sizeof SPOTS / sizeof SPOTS[0]); j++) {
            int i = (int)(SPOTS[j][0] * (SPINE - 1) + 0.5f);
            float r = o->br[i] * SPOTS[j][1];
            gfx_disc(cv, o->bx[i] + ux * r, o->by[i] + uy * r, fmaxf(0.55f, 0.12f * r3), o->mark, 200);
        }
    }

    /* the gill's edge, the eye with its glint, the side fin over the body */
    gfx_line(cv, o->bx[1] + ux * 0.6f * o->br[1], o->by[1] + uy * 0.6f * o->br[1],
             o->bx[2] - ux * 0.5f * o->br[2], o->by[2] - uy * 0.5f * o->br[2], 0.8f, o->back, 80);
    gfx_disc(cv, o->ex, o->ey, o->er, RGB(236, 236, 226), 256);
    gfx_disc(cv, o->ex + o->facing * 0.15f * o->er, o->ey, o->er * 0.62f, RGB(14, 14, 18), 256);
    gfx_dot(cv, o->ex - 0.2f * o->er, o->ey - 0.35f * o->er, RGB(255, 255, 255), 200);
    gfx_tri(cv, o->pect[0], o->pect[1], o->pect[2], o->pect[3], o->pect[4], o->pect[5], o->fin, 150);
    if (sp->marks & MARK_FEELERS) {
        gfx_line(cv, o->feel[0], o->feel[1], o->feel[2], o->feel[3], 0.9f, o->fin, 200);
        gfx_line(cv, o->feel[4], o->feel[5], o->feel[6], o->feel[7], 0.9f, o->fin, 200);
    }
}

/* the fish in the back half of the tank, or in the front half: the middle plants go between */
static void fishes(canvas_t *cv, int back)
{
    const view_t *v = &g_view;
    for (int n = 0; n < v->nfish; n++) {
        const look_t *o = &v->fish[v->order[n]];
        if ((o->z >= 0.5f) == (back != 0)) {
            fish(cv, o);
        }
    }
}

static void flakes(canvas_t *cv)
{
    const float spin = g_view.spin, s = 1.5f * SC;
    for (int i = 0; i < MAX_FLAKES; i++) {
        const flake_t *k = &g_flakes[i];
        if (!k->live || !gfx_touches(cv, (int)(k->y - 3.0f), (int)(k->y + 3.0f))) {
            continue;
        }
        float a = k->seed + (k->down ? 0.0f : spin);
        uint32_t c = k->seed > PI ? RGB(232, 150, 60) : RGB(206, 92, 48);
        gfx_tri(cv, k->x + cosf(a) * s, k->y + sinf(a) * s, k->x + cosf(a + 2.2f) * s * 0.8f, k->y + sinf(a + 2.2f) * s * 0.8f,
                k->x + cosf(a + 4.1f) * s, k->y + sinf(a + 4.1f) * s, c, 256);
    }
}

static void bubbles(canvas_t *cv)
{
    for (int i = 0; i < MAX_BUBBLES; i++) {
        const bubble_t *b = &g_bubbles[i];
        if (!b->live) {
            continue;
        }
        if (b->live == 2) {                            /* the pop: a ring that opens and fades */
            float a = (float)(g_view.now - b->born) / 260.0f;
            if (a < 1.0f) {
                gfx_ring(cv, b->x, b->y, b->r * (1.0f + 1.6f * a), 0.8f, RGB(230, 248, 255), (int)(200.0f * (1.0f - a)));
            }
            continue;
        }
        if (!gfx_touches(cv, (int)(b->y - b->r - 2.0f), (int)(b->y + b->r + 2.0f))) {
            continue;
        }
        gfx_disc(cv, b->x, b->y, b->r, RGB(200, 236, 255), 45);
        gfx_ring(cv, b->x, b->y, b->r, 0.9f, RGB(225, 246, 255), b->small ? 140 : 200);
        gfx_dot(cv, b->x - 0.35f * b->r, b->y - 0.35f * b->r, RGB(255, 255, 255), 230);
    }
}

static void motes(canvas_t *cv)
{
    for (int i = 0; i < MAX_MOTES; i++) {
        gfx_dot(cv, g_motes[i].x, g_motes[i].y, RGB(220, 240, 255), 70);
    }
}

void scene_strip(canvas_t *cv)
{
    const view_t *v = &g_view;
    background(cv);
    blades(cv, 0);
    stones(cv);
    fishes(cv, 1);
    blades(cv, 1);
    flakes(cv);
    fishes(cv, 0);
    bubbles(cv);
    blades(cv, 2);
    motes(cv);
    if (v->tap_age < 0.6f) {                           /* the finger's touch, a ring on the glass */
        float a = v->tap_age / 0.6f;
        gfx_ring(cv, v->tap_x, v->tap_y, (4.0f + 30.0f * a) * SC, 1.4f * SC, RGB(230, 248, 255), (int)(200.0f * (1.0f - a)));
    }
    if (gfx_touches(cv, 0, HOOD_H)) {                  /* the thermometer on the lid, its heater lamp */
        int w = micro_width(v->temp, 1), y = (HOOD_H - 6) / 2;
        int x = GFX_ROUND ? (GFX_W - w) / 2 + 4 : GFX_W - 6 - w;   /* a round glass: the middle of the lid */
        micro_text(cv, x, y, v->temp, RGB(130, 220, 255), 256, 1);
        gfx_glow(cv, (float)(x - 6), (float)HOOD_H * 0.5f - 0.5f, 3.0f * SC, RGB(255, 140, 40), 220);
    }
}
