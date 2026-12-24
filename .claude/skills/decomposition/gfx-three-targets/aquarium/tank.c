/* the aquarium's model: what lives in the tank and how it moves (see tank.h).
 * it steps in fixed ticks of 10 ms: a board at 20 frames a second, a PC and a page at 60 see the
 * same fish in the same places at the same time. after the ticks, scene_frame works out every
 * shape of the frame once (look_fish, look_blades), so the strips only draw.
 * all chance comes from one seeded generator: a run is the same every time */
#include <math.h>
#include <stdio.h>
#include <string.h>
#include "scene.h"
#include "tank.h"

/* the fish. sizes in design pixels (a 240-row screen), colours as they are near the front glass */
const species_t SPECIES[] = {
    /* a neon tetra: small, silver, its blue line lit when it turns to the light, red behind; a school */
    { 17.0f, 0.30f, RGB(176, 184, 192), RGB(120, 128, 124), RGB(228, 230, 234), RGB(205, 214, 224),
      RGB(40, 205, 255), RGB(232, 42, 52), MARK_STRIPE | MARK_REAR, 0, TAIL_FORK, 0.34f,
      0.55f, 0.55f, 0.22f, 0.50f, 26.0f, ZONE_MID, 1, 8 },
    /* an angelfish: tall, three dark bands, long fins swept back, two feelers, slow */
    { 27.0f, 0.92f, RGB(208, 208, 202), RGB(172, 168, 154), RGB(236, 236, 230), RGB(216, 216, 206),
      RGB(46, 44, 50), 0, MARK_BANDS | MARK_FEELERS, 3, TAIL_FAN, 0.42f,
      1.90f, 1.02f, 0.12f, 2.00f, 13.0f, ZONE_MID, 0, 2 },
    /* a red platy: round, a fan tail, near the top */
    { 20.0f, 0.42f, RGB(250, 112, 38), RGB(214, 70, 28), RGB(255, 186, 118), RGB(255, 138, 58),
      0, 0, MARK_NONE, 0, TAIL_FAN, 0.36f,
      0.75f, 0.60f, 0.22f, 0.60f, 20.0f, ZONE_TOP, 0, 2 },
    /* a yellow platy, the same fish in another colour */
    { 19.0f, 0.42f, RGB(252, 206, 58), RGB(226, 160, 40), RGB(255, 234, 150), RGB(255, 196, 70),
      0, 0, MARK_NONE, 0, TAIL_FAN, 0.36f,
      0.75f, 0.60f, 0.22f, 0.60f, 20.0f, ZONE_TOP, 0, 2 },
    /* a corydoras: spotted, lives on the sand, now and then darts up for a gulp of air */
    { 18.0f, 0.36f, RGB(176, 164, 142), RGB(124, 112, 96), RGB(224, 214, 194), RGB(194, 184, 164),
      RGB(70, 64, 54), 0, MARK_SPOTS, 0, TAIL_FORK, 0.30f,
      0.95f, 0.45f, 0.18f, 0.45f, 12.0f, ZONE_BED, 0, 3 },
};
#define NSPECIES ((int)(sizeof SPECIES / sizeof SPECIES[0]))

/* a body's half height along it, nose to tail: 0.18 + 0.82 sin(pi (0.12 + 0.88 s^0.75)) */
const float PROFILE[SPINE] = { 0.482f, 0.826f, 0.964f, 1.000f, 0.961f, 0.863f, 0.724f, 0.555f, 0.371f, 0.180f };

float prof_at(float s)
{
    float p = s * (SPINE - 1);
    int i = (int)p;
    if (i < 0) {
        return PROFILE[0];
    }
    if (i >= SPINE - 1) {
        return PROFILE[SPINE - 1];
    }
    float f = p - (float)i;
    return PROFILE[i] + (PROFILE[i + 1] - PROFILE[i]) * f;
}

view_t   g_view;
bubble_t g_bubbles[MAX_BUBBLES];
flake_t  g_flakes[MAX_FLAKES];
blade_t  g_blades[MAX_BLADES];
int      g_nblades;
mote_t   g_motes[MAX_MOTES];
stone_t  g_stones[MAX_STONES];
int      g_nstones;
float    g_air_x;

static fish_t   s_fish[MAX_FISH];
static int      s_nfish;
static uint32_t s_rng = 0x2545F491u;
static uint32_t s_sim;                /* the model's clock, ms */
static int      s_started;
static uint32_t s_next_bubble, s_next_pearl;
static int      s_tap, s_tap_x, s_tap_y, s_finger;
static uint32_t s_tap_ms, s_food_ms;

static float rnd(void)                /* 0 .. 1, xorshift32 */
{
    s_rng ^= s_rng << 13;
    s_rng ^= s_rng >> 17;
    s_rng ^= s_rng << 5;
    return (float)(s_rng >> 8) * (1.0f / 16777216.0f);
}

static float between(float a, float b)
{
    return a + (b - a) * rnd();
}

static float clampf(float v, float lo, float hi)
{
    return v < lo ? lo : v > hi ? hi : v;
}

static float sand_at(float x)
{
    int i = (int)x;
    if (i < 0) {
        i = 0;
    }
    if (i > GFX_W - 1) {
        i = GFX_W - 1;
    }
    return g_view.sand[i];
}

/* where a slow movement of the given period is at the clock `now`, an angle of 0 .. 2 PI. worked out from the whole
 * milliseconds, never as seconds times a speed: sinf of an angle past 2^7 PI / 2 (about 201) takes a far slower path in
 * the boards' C library, and seconds since the start pass that within minutes. on the 3.5" CYD the world's time per
 * frame went from 13 ms to 57 ms in four and a half minutes before this */
static float phase_at(uint32_t now, uint32_t period_ms)
{
    return 2.0f * PI * (float)(now % period_ms) / (float)period_ms;
}

/* the surface, a sum of two slow waves, 4.8 s and 7.0 s */
static float surface_at(float x, uint32_t now)
{
    return WATER_Y + SC * (1.1f * sinf(x * 0.045f / SC + phase_at(now, 4833))
                         + 0.7f * sinf(x * 0.11f / SC - phase_at(now, 6981)));
}

const char *scene_name(void)
{
    return "aquarium";
}

/* ---- the tank as it is set up ---- */

static void add_plant(float xf, int layer, int n, int leaf, float lo, float hi, float w, float spread,
                      uint32_t colour, uint32_t tip)
{
    const float water = SAND_Y - WATER_Y;
    for (int i = 0; i < n && g_nblades < MAX_BLADES; i++) {
        blade_t *b = &g_blades[g_nblades++];
        float at = n > 1 ? (float)i / (float)(n - 1) - 0.5f : 0.0f;
        b->x = xf * GFX_W + at * 6.0f * SC + between(-1.0f, 1.0f) * SC;
        b->y = sand_at(b->x) + 2.0f * SC;
        b->len = water * between(lo, hi);
        b->w = w * SC * between(0.8f, 1.1f);
        b->lean = spread * at + between(-0.08f, 0.08f);
        b->sway = leaf ? 0.12f : 0.42f;
        b->seed = between(0.0f, 2.0f * PI);
        b->leaf = (uint8_t)leaf;
        b->layer = (uint8_t)layer;
        b->colour = colour;
        b->tip = tip;
    }
}

static void add_stone(float x, float rx, float ry, uint32_t c, int big)
{
    if (g_nstones >= MAX_STONES) {
        return;
    }
    stone_t *s = &g_stones[g_nstones++];
    s->x = x;
    s->rx = rx;
    s->ry = ry;
    s->y = sand_at(x) + ry * 0.35f;
    s->colour = c;
    s->big = (uint8_t)big;
}

static void place_fish(fish_t *f)
{
    const species_t *sp = &SPECIES[f->kind];
    float half = sp->len * SC * 0.5f;
    f->tx = between(half + 10.0f * SC, GFX_W - half - 10.0f * SC);
    float top = WATER_Y + 10.0f * SC, bottom = SAND_Y - 12.0f * SC, h = bottom - top;
    if (sp->zone == ZONE_TOP) {
        f->ty = between(top, top + h * 0.45f);
    } else if (sp->zone == ZONE_MID) {
        f->ty = between(top + h * 0.20f, top + h * 0.80f);
    } else {
        f->ty = sand_at(f->tx) - sp->len * sp->tall * 0.5f * SC - 1.0f;
    }
    f->tz = sp->zone == ZONE_BED ? between(0.0f, 0.5f) : between(0.0f, 1.0f);
}

void scene_init(void)
{
    memset(&g_view, 0, sizeof g_view);
    memset(s_fish, 0, sizeof s_fish);
    memset(g_bubbles, 0, sizeof g_bubbles);
    memset(g_flakes, 0, sizeof g_flakes);
    s_rng = 0x2545F491u;
    s_started = 0;
    s_nfish = 0;
    g_nblades = 0;
    g_nstones = 0;
    s_tap = 0;
    s_finger = 0;

    /* the sand: two long waves, made once */
    g_view.sand_lo = 1e9f;
    for (int x = 0; x < GFX_W; x++) {
        float s = SAND_Y + SC * (3.0f * sinf((float)x * 0.021f / SC + 0.5f) + 1.6f * sinf((float)x * 0.067f / SC + 2.0f));
        g_view.sand[x] = s;
        if (s < g_view.sand_lo) {
            g_view.sand_lo = s;
        }
    }
    /* the water's colour by depth: bright under the lamp, deep blue at the sand */
    const uint32_t c0 = RGB(64, 182, 226), c1 = RGB(26, 112, 190), c2 = RGB(12, 50, 116);
    for (int y = 0; y < GFX_H; y++) {
        float t = clampf(((float)y - WATER_Y) / (SAND_Y - WATER_Y), 0.0f, 1.0f);
        g_view.water[y] = t < 0.5f ? gfx_mix(c0, c1, (uint32_t)(t * 512.0f))
                                   : gfx_mix(c1, c2, (uint32_t)((t - 0.5f) * 512.0f));
    }

    /* plants: ribbons behind, a broad-leaved rosette in the middle, a few in front */
    add_plant(0.10f, 0, 6, 0, 0.55f, 0.88f, 2.6f, 0.50f, RGB(36, 120, 66), RGB(108, 196, 104));
    add_plant(0.50f, 0, 4, 0, 0.45f, 0.70f, 2.4f, 0.40f, RGB(34, 112, 70), RGB(96, 184, 100));
    add_plant(0.29f, 1, 7, 1, 0.26f, 0.42f, 6.5f, 1.20f, RGB(30, 116, 58), RGB(96, 186, 82));
    add_plant(0.79f, 1, 5, 0, 0.50f, 0.80f, 2.6f, 0.45f, RGB(40, 126, 70), RGB(116, 202, 110));
    add_plant(0.04f, 2, 5, 1, 0.18f, 0.30f, 6.0f, 0.90f, RGB(26, 104, 52), RGB(84, 170, 74));
    add_plant(0.97f, 2, 4, 0, 0.35f, 0.60f, 2.8f, 0.35f, RGB(32, 110, 60), RGB(100, 188, 96));

    /* two rocks, pebbles on the sand, and the air stone the bubbles come from */
    add_stone(0.63f * GFX_W, 0.075f * GFX_W, 0.070f * GFX_H, RGB(112, 114, 120), 1);
    add_stone(0.72f * GFX_W, 0.040f * GFX_W, 0.040f * GFX_H, RGB(98, 94, 92), 1);
    static const uint32_t PEBBLE[4] = { RGB(214, 200, 176), RGB(150, 146, 140), RGB(176, 140, 104), RGB(232, 226, 214) };
    for (int i = 0; i < 16; i++) {
        float r = between(1.5f, 3.4f) * SC;
        add_stone(between(4.0f, GFX_W - 4.0f), r, r * 0.7f, PEBBLE[i & 3], 0);
    }
    g_air_x = 0.88f * GFX_W;

    /* the fish, each species in its zone, a school starting together */
    for (int k = 0; k < NSPECIES; k++) {
        int lead = s_nfish;
        for (int n = 0; n < SPECIES[k].count && s_nfish < MAX_FISH; n++) {
            fish_t *f = &s_fish[s_nfish];
            f->kind = (uint8_t)k;
            f->lead = (uint8_t)(SPECIES[k].school ? lead : s_nfish);
            place_fish(f);
            f->x = f->tx;
            f->y = f->ty;
            f->z = f->tz;
            if (SPECIES[k].school && n > 0) {
                f->ox = between(-24.0f, 24.0f) * SC;
                f->oy = between(-11.0f, 11.0f) * SC;
                f->x = s_fish[lead].x + f->ox;
                f->y = s_fish[lead].y + f->oy;
                f->z = clampf(s_fish[lead].z + between(-0.2f, 0.2f), 0.0f, 1.0f);
            }
            f->yaw = rnd() < 0.5f ? 0.0f : PI;
            f->phase = between(0.0f, 2.0f * PI);
            f->mode = SPECIES[k].zone == ZONE_BED ? MODE_REST : MODE_SWIM;
            f->until = (uint32_t)between(500.0f, 4000.0f);
            place_fish(f);                             /* and somewhere to go */
            s_nfish++;
        }
    }

    for (int i = 0; i < MAX_MOTES; i++) {
        g_motes[i].x = between(0.0f, GFX_W);
        g_motes[i].y = between(WATER_Y, SAND_Y);
        g_motes[i].vx = between(-2.0f, 2.0f) * SC;
        g_motes[i].vy = between(-1.0f, 1.5f) * SC;
    }
}

/* ---- the model, one tick ---- */

static flake_t *nearest_flake(const fish_t *f, int bed)
{
    flake_t *best = 0;
    float bd = 1e9f;
    for (int i = 0; i < MAX_FLAKES; i++) {
        flake_t *k = &g_flakes[i];
        if (!k->live || (k->down && !bed)) {
            continue;                                  /* only the sand fish eat from the sand */
        }
        float dx = k->x - f->x, dy = k->y - f->y, d = dx * dx + dy * dy;
        if (d < bd) {
            bd = d;
            best = k;
        }
    }
    return best;
}

static void fish_tick(fish_t *f, int i, uint32_t now, float dt)
{
    const species_t *sp = &SPECIES[f->kind];
    const int bed = sp->zone == ZONE_BED;
    const float len = sp->len * SC;
    float speed = sp->speed * SC;
    float facing = cosf(f->yaw);

    if (f->called && now >= f->wake) {                 /* the tap has reached it */
        f->called = 0;
        f->mode = MODE_COME;
        f->until = now + 9000;
    }

    switch (f->mode) {
    case MODE_COME: {
        flake_t *k = nearest_flake(f, bed);
        speed *= 2.2f;
        if (k) {
            f->tx = k->x;
            f->ty = k->y;
            float hx = f->x + facing * len * 0.45f, dx = k->x - hx, dy = k->y - f->y;
            if (dx * dx + dy * dy < (2.5f * SC + len * 0.12f) * (2.5f * SC + len * 0.12f)) {
                k->live = 0;                           /* eaten */
                f->mode = MODE_GULP;
                f->until = now + 300;
            }
        } else if (now > s_food_ms + 1500 || now > f->until) {
            f->mode = bed ? MODE_REST : MODE_SWIM;     /* nothing left: back to its own life */
            f->until = now + (uint32_t)between(2000.0f, 6000.0f);
            place_fish(f);
        } else {
            f->tx = (float)s_tap_x;
            f->ty = clampf((float)s_tap_y, WATER_Y + 8.0f * SC, SAND_Y - 8.0f * SC);
        }
        break;
    }
    case MODE_GULP:
        if (now >= f->until) {
            f->mode = MODE_COME;
            f->until = now + 6000;
        }
        break;
    case MODE_HOVER:
    case MODE_REST:
        if (now >= f->until) {
            place_fish(f);
            f->mode = MODE_SWIM;
            f->until = now + (uint32_t)between(4000.0f, 9000.0f);
            if (bed && nearest_flake(f, 1)) {          /* food on the sand: a sand fish goes for it */
                f->mode = MODE_COME;
                f->until = now + 8000;
            } else if (bed && rnd() < 0.25f) {         /* up for a gulp of air */
                f->ty = surface_at(f->tx, now) + 3.0f * SC;
            }
        }
        break;
    default: {                                         /* MODE_SWIM */
        float dx = f->tx - f->x, dy = f->ty - f->y;
        if (dx * dx + dy * dy < 16.0f * SC * SC || now >= f->until) {
            if (bed && f->y < WATER_Y + 14.0f * SC) {  /* had its air: back down */
                place_fish(f);
                f->until = now + 6000;
            } else {
                f->mode = bed ? MODE_REST : MODE_HOVER;
                f->until = now + (uint32_t)(bed ? between(3000.0f, 9000.0f) : between(400.0f, 2500.0f));
            }
        }
        break;
    }
    }

    /* a school: the others keep their places round the leader, and never hover alone */
    const fish_t *lead = &s_fish[f->lead];
    if (f->lead != i && (f->mode == MODE_SWIM || f->mode == MODE_HOVER)) {
        f->mode = MODE_SWIM;
        f->tx = lead->x + f->ox * (lead->yaw > PI * 0.5f ? -1.0f : 1.0f);
        f->ty = lead->y + f->oy;
        f->tz = clampf(lead->z + f->oy * 0.01f / SC, 0.0f, 1.0f);
        float dx = f->tx - f->x, dy = f->ty - f->y, d = sqrtf(dx * dx + dy * dy);
        speed *= clampf(d / (20.0f * SC), 0.4f, 1.8f);
    }

    /* where it wants to go, how fast: slowing as it arrives, standing still to hover or rest */
    float dx = f->tx - f->x, dy = f->ty - f->y, d = sqrtf(dx * dx + dy * dy);
    float want = (f->mode == MODE_HOVER || f->mode == MODE_REST || f->mode == MODE_GULP) ? 0.0f
                 : speed * clampf(d / (14.0f * SC), 0.0f, 1.0f);
    float wx = d > 0.01f ? dx / d * want : 0.0f, wy = d > 0.01f ? dy / d * want : 0.0f;
    float climb = (f->mode == MODE_COME || bed) ? 1.0f : 0.55f;   /* fish swim level, mostly */
    wy = clampf(wy, -speed * climb, speed * climb);
    float k = clampf(dt * 2.4f, 0.0f, 1.0f);
    f->vx += (wx - f->vx) * k;
    f->vy += (wy - f->vy) * k;
    if (f->vx * facing < 0.0f) {
        f->vx *= 0.94f;                                /* it slows while it turns round */
    }
}

static void fish_apart(float dt)
{
    for (int i = 0; i < s_nfish; i++) {
        for (int j = i + 1; j < s_nfish; j++) {
            fish_t *a = &s_fish[i], *b = &s_fish[j];
            if (fabsf(a->z - b->z) > 0.3f) {
                continue;                              /* one passes behind the other */
            }
            float near = (SPECIES[a->kind].len + SPECIES[b->kind].len) * 0.42f * SC;
            float dx = b->x - a->x, dy = b->y - a->y, d2 = dx * dx + dy * dy;
            if (d2 >= near * near || d2 < 1e-4f) {
                continue;
            }
            float d = sqrtf(d2), push = (near - d) / near * 40.0f * SC * dt;
            a->vx -= dx / d * push;
            a->vy -= dy / d * push * 0.5f;
            b->vx += dx / d * push;
            b->vy += dy / d * push * 0.5f;
        }
    }
}

static void fish_move(fish_t *f, float dt, uint32_t now)
{
    const species_t *sp = &SPECIES[f->kind];
    const float half = sp->len * SC * 0.5f, hh = sp->len * sp->tall * 0.5f * SC;
    f->x += f->vx * dt;
    f->y += f->vy * dt;
    f->z += (f->tz - f->z) * clampf(dt * 0.3f, 0.0f, 1.0f);
    float top = surface_at(f->x, now) + hh + 1.0f, bottom = sand_at(f->x) - hh - 1.0f;
    f->x = clampf(f->x, half + 2.0f, GFX_W - half - 2.0f);
    f->y = clampf(f->y, top, bottom);

    /* the turn: the body seen from the side narrows to nothing and opens the other way, 0.45 s */
    float want = f->vx > 2.0f * SC ? 0.0f : f->vx < -2.0f * SC ? PI : (f->yaw < PI * 0.5f ? 0.0f : PI);
    float step = PI / 0.45f * dt;
    if (f->yaw < want) {
        f->yaw = fminf(want, f->yaw + step);
    } else if (f->yaw > want) {
        f->yaw = fmaxf(want, f->yaw - step);
    }
    float pitch = clampf(atan2f(f->vy, fabsf(f->vx) + 8.0f * SC), -0.35f, 0.35f);
    f->pitch += (pitch - f->pitch) * clampf(dt * 5.0f, 0.0f, 1.0f);

    /* the tail beats faster the faster it swims; resting it only breathes */
    float v = sqrtf(f->vx * f->vx + f->vy * f->vy) / (sp->speed * SC);
    float hz = 0.8f + 2.6f * clampf(v, 0.0f, 2.0f);
    /* the fins beat at 0.7 and 1.4 times the tail: 20 PI is whole turns of all three, and small enough for sinf */
    f->phase += 2.0f * PI * hz * dt;
    if (f->phase > 20.0f * PI) {
        f->phase -= 20.0f * PI;
    }
}

static void bubble_add(float x, float y, float r, int small, uint32_t now)
{
    for (int i = 0; i < MAX_BUBBLES; i++) {
        bubble_t *b = &g_bubbles[i];
        if (b->live) {
            continue;
        }
        b->live = 1;
        b->small = (uint8_t)small;
        b->x = b->x0 = x;
        b->y = y;
        b->r = r;
        b->vy = -4.0f * SC;
        b->seed = between(0.0f, 2.0f * PI);
        b->born = now;
        return;
    }
}

static void bubbles_tick(uint32_t now, float dt)
{
    if (now >= s_next_bubble) {                        /* the air stone, in little bursts */
        float r = (0.8f + 1.5f * rnd() * rnd()) * SC;
        bubble_add(g_air_x + between(-1.5f, 1.5f) * SC, sand_at(g_air_x) - 3.0f * SC, r, 0, now);
        s_next_bubble = now + (uint32_t)(rnd() < 0.15f ? between(10.0f, 30.0f) : between(60.0f, 170.0f));
    }
    if (now >= s_next_pearl) {                         /* a leaf in the light lets a tiny bubble go */
        int tries = 8;
        while (tries--) {
            int i = (int)(rnd() * g_nblades);
            if (i < g_nblades && g_blades[i].leaf) {
                const blade_look_t *l = &g_view.blade[i];
                bubble_add(l->px[BLADE_SEG], l->py[BLADE_SEG], between(0.5f, 0.8f) * SC, 1, now);
                break;
            }
        }
        s_next_pearl = now + (uint32_t)between(500.0f, 1800.0f);
    }
    for (int i = 0; i < MAX_BUBBLES; i++) {
        bubble_t *b = &g_bubbles[i];
        if (b->live == 2) {
            if (now - b->born > 260) {
                b->live = 0;                           /* the pop is over */
            }
            continue;
        }
        if (!b->live) {
            continue;
        }
        float top = b->small ? 9.0f * SC : (22.0f + 12.0f * b->r / SC) * SC;
        b->vy = fmaxf(b->vy - 40.0f * SC * dt, -top);  /* faster as it rises, up to its own speed */
        b->y += b->vy * dt;
        float age = (float)(now - b->born) * 0.001f;
        b->x = b->x0 + (0.5f * SC + b->r * 0.6f) * sinf(age * 6.0f + b->seed);
        b->r *= 1.0f + 0.03f * dt;                     /* less water above it, a little bigger */
        if (b->y - b->r <= surface_at(b->x, now)) {
            b->live = 2;                               /* at the surface: it pops */
            b->born = now;
            b->y = surface_at(b->x, now);
        }
    }
}

static void flakes_tick(float dt, uint32_t now)
{
    const float rock = phase_at(now, 3142);
    for (int i = 0; i < MAX_FLAKES; i++) {
        flake_t *k = &g_flakes[i];
        if (!k->live || k->down) {
            continue;
        }
        k->y += 6.0f * SC * dt;                        /* food sinks slowly, rocking */
        k->x += sinf(rock + k->seed) * 3.0f * SC * dt;
        if (k->y >= sand_at(k->x) - 1.0f) {
            k->y = sand_at(k->x) - 1.0f;
            k->down = 1;
        }
    }
}

static void tap_tick(uint32_t now)
{
    if (!s_tap) {
        return;
    }
    s_tap = 0;
    s_tap_ms = now;
    s_food_ms = now;
    float fy = clampf((float)s_tap_y, WATER_Y + 4.0f * SC, SAND_Y - 6.0f * SC);
    int n = 5;
    for (int i = 0; i < MAX_FLAKES && n; i++) {        /* a pinch of food where the finger was */
        flake_t *k = &g_flakes[i];
        if (k->live) {
            continue;
        }
        k->live = 1;
        k->down = 0;
        k->x = (float)s_tap_x + between(-7.0f, 7.0f) * SC;
        k->y = fy + between(-4.0f, 4.0f) * SC;
        k->seed = between(0.0f, 2.0f * PI);
        n--;
    }
    for (int i = 0; i < s_nfish; i++) {                /* the near ones notice first */
        fish_t *f = &s_fish[i];
        float dx = f->x - (float)s_tap_x, dy = f->y - fy;
        f->called = 1;
        f->wake = now + 120 + (uint32_t)(sqrtf(dx * dx + dy * dy) * 3.0f / SC + between(0.0f, 500.0f));
    }
}

static void motes_tick(float dt)
{
    for (int i = 0; i < MAX_MOTES; i++) {
        mote_t *m = &g_motes[i];
        m->x += m->vx * dt;
        m->y += m->vy * dt;
        if (m->x < 0) {
            m->x += GFX_W;
        }
        if (m->x >= GFX_W) {
            m->x -= GFX_W;
        }
        if (m->y < WATER_Y + 4.0f * SC || m->y > SAND_Y) {
            m->vy = -m->vy;
        }
    }
}

static void tick(uint32_t now)
{
    const float dt = TICK_MS * 0.001f;
    tap_tick(now);
    for (int i = 0; i < s_nfish; i++) {
        fish_tick(&s_fish[i], i, now, dt);
    }
    fish_apart(dt);
    for (int i = 0; i < s_nfish; i++) {
        fish_move(&s_fish[i], dt, now);
    }
    bubbles_tick(now, dt);
    flakes_tick(dt, now);
    motes_tick(dt);
}

void scene_touch(int x, int y, int down)
{
    if (down && !s_finger) {                           /* a new tap: food, and every fish comes */
        s_tap = 1;
        s_tap_x = x;
        s_tap_y = y;
    }
    s_finger = down;
}

/* ---- once a frame: every shape the strips will draw ---- */

static void look_blades(uint32_t now)
{
    const float sway = phase_at(now, 7854);

    /* what is the same for every blade, worked out once: how much each joint bends, how wide a leaf is there */
    static float bend[BLADE_SEG + 1], leafw[BLADE_SEG + 1];
    if (bend[BLADE_SEG] == 0.0f) {
        for (int s = 0; s <= BLADE_SEG; s++) {
            float u = (float)s / BLADE_SEG;
            bend[s] = powf(u, 1.2f);
            leafw[s] = powf(sinf(PI * (0.08f + 0.84f * u)), 0.8f);
        }
    }
    g_view.nblades = g_nblades;
    for (int i = 0; i < g_nblades; i++) {
        const blade_t *b = &g_blades[i];
        blade_look_t *l = &g_view.blade[i];
        float x = b->x, y = b->y, seg = b->len / BLADE_SEG;
        l->y0 = l->y1 = y;
        for (int s = 0; s <= BLADE_SEG; s++) {
            float u = (float)s / BLADE_SEG;
            l->px[s] = x;
            l->py[s] = y;
            l->pw[s] = fmaxf(0.8f, b->leaf ? b->w * leafw[s] : b->w * (1.0f - 0.55f * u));
            if (y < l->y0) {
                l->y0 = y;
            }
            /* the wave runs up the blade, bending the tip most */
            float a = b->lean + b->sway * bend[s] * sinf(sway + b->seed - (float)s * 0.45f);
            x += seg * sinf(a);
            y -= seg * cosf(a);
            if (y < WATER_Y + 3.0f * SC) {
                y = WATER_Y + 3.0f * SC;               /* a long ribbon lies along the surface */
                x += seg * 0.5f * (b->lean >= 0.0f ? 1.0f : -1.0f);
            }
        }
        l->y0 -= 6.0f * SC;
        l->y1 += 6.0f * SC;
    }
}

/* a fish's shapes: drawn as if it faced right and tilted by its pitch, then mirrored by cos(yaw).
 * through a turn cos(yaw) passes 0 and the body narrows to a sliver: it looks like a turn in 3D */
static void look_fish(look_t *o, const fish_t *f)
{
    const species_t *sp = &SPECIES[f->kind];
    const float k = (1.0f - 0.28f * f->z) * SC;        /* nearer the glass is bigger */
    const float L = sp->len * k, hh = L * sp->tall * 0.5f;
    const float fc = cosf(f->yaw), cp = cosf(f->pitch), sn = sinf(f->pitch);
    float minx = 1e9f, maxx = -1e9f, miny = 1e9f, maxy = -1e9f;
#define TX(lx, ly) (f->x + fc * ((lx) * cp - (ly) * sn))
#define TY(lx, ly) (f->y + ((lx) * sn + (ly) * cp))
#define PUT(arr, i, lx, ly) do { float _x = TX(lx, ly), _y = TY(lx, ly); (arr)[2 * (i)] = _x; (arr)[2 * (i) + 1] = _y; \
    minx = fminf(minx, _x); maxx = fmaxf(maxx, _x); miny = fminf(miny, _y); maxy = fmaxf(maxy, _y); } while (0)
#define LX(s) (L * (0.45f - (s)))
#define BEND(s) (0.035f * L * (s) * (s) * sinf(f->phase - 2.2f * (s)))

    o->kind = f->kind;
    o->facing = fc;
    o->z = f->z;
    o->upx = fc * sn;
    o->upy = -cp;
    float rmax = 0;
    for (int i = 0; i < SPINE; i++) {
        float s = (float)i / (SPINE - 1);
        float lx = LX(s), ly = BEND(s);
        o->bx[i] = TX(lx, ly);
        o->by[i] = TY(lx, ly);
        o->br[i] = fmaxf(hh * PROFILE[i], 0.6f);
        rmax = fmaxf(rmax, o->br[i]);
        minx = fminf(minx, o->bx[i]);
        maxx = fmaxf(maxx, o->bx[i]);
        miny = fminf(miny, o->by[i]);
        maxy = fmaxf(maxy, o->by[i]);
    }

    /* the tail: seen from the side it beats towards us and away, so it narrows and widens */
    const float lt = LX(1.0f), yt = BEND(1.0f), T = sp->tail_len * L;
    const float kx = 0.55f + 0.45f * fabsf(cosf(f->phase)), swing = 0.12f * hh * sinf(f->phase);
    const float rr = fmaxf(o->br[SPINE - 1] * 1.1f, 0.8f * SC);
    if (sp->tail == TAIL_FAN) {
        const float sp_ = hh * 1.25f;
        o->ntail = 6;
        PUT(o->tail, 0, lt + 0.3f, yt - rr);
        PUT(o->tail, 1, lt - 0.55f * T * kx, yt - 0.80f * sp_ + 0.5f * swing);
        PUT(o->tail, 2, lt - T * kx, yt - 0.60f * sp_ + swing);
        PUT(o->tail, 3, lt - T * kx, yt + 0.60f * sp_ + swing);
        PUT(o->tail, 4, lt - 0.55f * T * kx, yt + 0.80f * sp_ + 0.5f * swing);
        PUT(o->tail, 5, lt + 0.3f, yt + rr);
    } else {
        const float sp_ = hh * 1.1f;
        o->ntail = 3;
        PUT(o->tail, 0, lt + 0.3f, yt - rr);
        PUT(o->tail, 1, lt - T * kx, yt - sp_ + swing);
        PUT(o->tail, 2, lt - 0.45f * T * kx, yt + 0.5f * swing);
        PUT(o->tail2, 0, lt + 0.3f, yt + rr);
        PUT(o->tail2, 1, lt - T * kx, yt + sp_ + swing);
        PUT(o->tail2, 2, lt - 0.45f * T * kx, yt + 0.5f * swing);
    }

    /* the fins on its back and belly, their tips leaning back, fluttering a little */
    const float at = sp->dorsal_at, flut = 0.06f * hh * sinf(f->phase * 0.7f);
    const float d0 = sp->fin_from, d1 = sp->fin_from + 0.42f;
    PUT(o->dorsal, 0, LX(d0), BEND(d0) - hh * prof_at(d0) * 0.85f);
    PUT(o->dorsal, 1, LX(at), BEND(at) - hh * (prof_at(at) + sp->dorsal) + flut);
    PUT(o->dorsal, 2, LX(d1), BEND(d1) - hh * prof_at(d1) * 0.85f);
    PUT(o->anal, 0, LX(0.46f), BEND(0.46f) + hh * prof_at(0.46f) * 0.85f);
    PUT(o->anal, 1, LX(at), BEND(at) + hh * (prof_at(at) + sp->anal) - flut);
    PUT(o->anal, 2, LX(0.78f), BEND(0.78f) + hh * prof_at(0.78f) * 0.85f);

    /* the side fin rows the fish along when it hovers */
    const float fa = 0.5f + 0.35f * sinf(f->phase * 1.4f), pl = 0.55f * hh + 1.0f * SC, ps = LX(0.25f);
    PUT(o->pect, 0, ps + 0.6f, 0.15f * hh);
    PUT(o->pect, 1, ps - pl * cosf(fa), 0.25f * hh + pl * sinf(fa));
    PUT(o->pect, 2, ps - 0.9f, 0.35f * hh);

    if (sp->marks & MARK_FEELERS) {                    /* an angelfish's two long threads */
        PUT(o->feel, 0, LX(0.34f), hh * 0.85f);
        PUT(o->feel, 1, LX(0.34f) - 0.45f * hh + swing, hh * 2.1f);
        PUT(o->feel, 2, LX(0.37f), hh * 0.80f);
        PUT(o->feel, 3, LX(0.37f) - 0.25f * hh + swing, hh * 1.9f);
    }

    o->ex = TX(L * 0.37f, -0.18f * hh);
    o->ey = TY(L * 0.37f, -0.18f * hh);
    o->er = fmaxf(0.16f * hh, 0.9f * SC);

    o->x0 = minx - rmax - 2.0f;
    o->x1 = maxx + rmax + 2.0f;
    o->y0 = miny - rmax - 2.0f;
    o->y1 = maxy + rmax + 2.0f;

    /* deeper in the tank the water's colour takes over: the depth in one mix, once a frame */
    int row = (int)clampf(f->y, 0.0f, GFX_H - 1.0f);
    const uint32_t w = g_view.water[row], fog = (uint32_t)(140.0f * f->z);
    o->body = gfx_mix(sp->body, w, fog);
    o->back = gfx_mix(sp->back, w, fog);
    o->belly = gfx_mix(sp->belly, w, fog);
    o->fin = gfx_mix(sp->fin, w, fog);
    o->mark = gfx_mix(sp->mark, w, fog);
    o->mark2 = gfx_mix(sp->mark2, w, fog);
#undef TX
#undef TY
#undef PUT
#undef LX
#undef BEND
}

void scene_frame(uint32_t now_ms)
{
    if (!s_started) {
        s_started = 1;
        s_sim = now_ms;
        s_next_bubble = s_next_pearl = now_ms;
        look_blades(now_ms);                           /* the leaves' tips, for the first pearls */
    }
    int n = 0;
    while (s_sim + TICK_MS <= now_ms && n < 300) {
        s_sim += TICK_MS;
        tick(s_sim);
        n++;
    }
    if (n == 300) {
        s_sim = now_ms;                                /* a page that slept: the tank skips ahead */
    }
    g_view.now = s_sim;
    g_view.spin = phase_at(s_sim, 4189);

    g_view.surf_lo = 1e9f;
    g_view.surf_hi = -1e9f;
    for (int x = 0; x < GFX_W; x++) {
        float s = surface_at((float)x, s_sim);
        g_view.surf[x] = s;
        g_view.surf_lo = fminf(g_view.surf_lo, s);
        g_view.surf_hi = fmaxf(g_view.surf_hi, s);
    }
    const float rx = phase_at(s_sim, 29920), rw = phase_at(s_sim, 16982), rk = phase_at(s_sim, 21666);
    for (int i = 0; i < 5; i++) {                      /* the lamp's light through the moving surface */
        g_view.ray_x[i] = GFX_W * (0.08f + 0.21f * (float)i) + 10.0f * SC * sinf(rx + (float)i * 1.7f);
        g_view.ray_w[i] = (7.0f + 3.0f * sinf(rw + (float)i)) * SC;
        g_view.ray_k[i] = 44.0f + 16.0f * sinf(rk + (float)i * 2.1f);
    }
    look_blades(s_sim);

    g_view.nfish = s_nfish;
    for (int i = 0; i < s_nfish; i++) {
        look_fish(&g_view.fish[i], &s_fish[i]);
        g_view.order[i] = (uint8_t)i;
    }
    for (int i = 1; i < s_nfish; i++) {                /* back to front: the deepest drawn first */
        uint8_t v = g_view.order[i];
        int j = i - 1;
        while (j >= 0 && s_fish[g_view.order[j]].z < s_fish[v].z) {
            g_view.order[j + 1] = g_view.order[j];
            j--;
        }
        g_view.order[j + 1] = v;
    }

    float temp = 25.0f + 0.35f * sinf(phase_at(s_sim, 90000));   /* the heater's slow cycle */
    snprintf(g_view.temp, sizeof g_view.temp, "%d.%d*C", (int)temp, (int)(temp * 10.0f) % 10);
    g_view.tap_x = (float)s_tap_x;
    g_view.tap_y = (float)s_tap_y;
    g_view.tap_age = s_tap_ms ? (float)(s_sim - s_tap_ms) * 0.001f : 99.0f;
}
