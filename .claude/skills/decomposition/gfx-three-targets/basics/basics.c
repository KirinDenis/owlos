/* basics - the first scene: what the renderer draws, on one screen.
 * a gradient walked by hand, a faint grid of whole pixels, boxes mixed over each other, a fan of
 * anti-aliased lines, a ring, a disc, light added by a glow, the pixel font, and a cube turning in
 * 3D. a tap turns the cube the other way; the finger leaves a ring where it is.
 * the rule it shows: scene_frame works out the cube once a frame, scene_strip only draws */
#include <math.h>
#include <stdio.h>
#include "scene.h"
#include "micro.h"

#define PI 3.14159265f

static uint32_t s_bg[GFX_H];          /* the background's colour for each row, made once */
static uint32_t s_last;               /* the frame before, ms */
static float    s_turn;               /* the cube's angle, radians */
static float    s_way = 1.0f;         /* 1 or -1: which way it turns, a tap changes it */
static float    s_fan;                /* the line fan's angle */
static float    s_pulse;              /* 0..1, the glow's breath */
static char     s_clock[16];          /* the time, as the strips write it */

static int      s_finger;             /* down now */
static float    s_fx, s_fy;           /* where */

/* the cube as the strips draw it: up to three faces seen, each four corners on the screen */
typedef struct {
    float    xy[8];
    uint32_t colour;
} face_t;
static face_t s_faces[3];
static int    s_nfaces;

/* the layout, from the screen's size: it works on 320x240, 480x320 and 240x240 */
#define CUBE_X  (GFX_W * 0.73f)
#define CUBE_Y  (GFX_H * 0.58f)
#define CUBE_R  (GFX_H * 0.20f)
#define SHAPES_X (GFX_W * 0.40f)
#define SHAPES_Y (GFX_H * 0.58f)

const char *scene_name(void)
{
    return "basics";
}

static uint32_t lerp_rgb(uint32_t a, uint32_t b, int t)          /* t 0..256 */
{
    return gfx_mix(a, b, (uint32_t)t);
}

void scene_init(void)
{
    const uint32_t top = RGB(24, 34, 58), bottom = RGB(6, 8, 14);
    for (int y = 0; y < GFX_H; y++) {
        s_bg[y] = lerp_rgb(top, bottom, y * 256 / (GFX_H - 1));
    }
    s_last = 0;
}

/* the cube's eight corners turned and put on the screen, then the faces that look at us */
static void cube_frame(void)
{
    static const signed char FACES[6][4] = {
        { 0, 1, 3, 2 }, { 4, 5, 7, 6 }, { 0, 1, 5, 4 }, { 2, 3, 7, 6 }, { 0, 2, 6, 4 }, { 1, 3, 7, 5 }
    };
    static const uint32_t HUES[6] = {
        RGB(255, 120, 80), RGB(80, 200, 255), RGB(120, 230, 120),
        RGB(250, 210, 90), RGB(200, 130, 255), RGB(255, 110, 170)
    };
    float ax = s_turn * 0.7f + 0.5f, ay = s_turn + 0.6f;   /* never face on: three faces seen */
    float sx = sinf(ax), cx = cosf(ax), sy = sinf(ay), cy = cosf(ay);
    float v[8][3], p[8][2];
    const float dist = 6.0f, focal = CUBE_R * 3.0f;
    for (int i = 0; i < 8; i++) {
        float x = (i & 1) ? 1.0f : -1.0f, y = (i & 2) ? 1.0f : -1.0f, z = (i & 4) ? 1.0f : -1.0f;
        float y1 = y * cx - z * sx, z1 = y * sx + z * cx;          /* round x */
        float x2 = x * cy + z1 * sy, z2 = -x * sy + z1 * cy;       /* round y */
        v[i][0] = x2;
        v[i][1] = y1;
        v[i][2] = z2 + dist;                                       /* in front of the eye */
        p[i][0] = CUBE_X + x2 * focal / v[i][2];
        p[i][1] = CUBE_Y + y1 * focal / v[i][2];
    }
    /* where the light comes from, towards the eye, up and to the left */
    const float lx = -0.40f, ly = -0.55f, lz = -0.73f;
    s_nfaces = 0;
    for (int f = 0; f < 6 && s_nfaces < 3; f++) {
        const signed char *q = FACES[f];
        float ux = v[q[1]][0] - v[q[0]][0], uy = v[q[1]][1] - v[q[0]][1], uz = v[q[1]][2] - v[q[0]][2];
        float wx = v[q[3]][0] - v[q[0]][0], wy = v[q[3]][1] - v[q[0]][1], wz = v[q[3]][2] - v[q[0]][2];
        float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
        float mx = 0, my = 0, mz = 0;                              /* the face's middle */
        for (int k = 0; k < 4; k++) {
            mx += v[q[k]][0] * 0.25f;
            my += v[q[k]][1] * 0.25f;
            mz += v[q[k]][2] * 0.25f;
        }
        /* the normal outwards: away from the cube's middle, which is at (0, 0, dist) */
        if (nx * mx + ny * my + nz * (mz - dist) < 0) {
            nx = -nx;
            ny = -ny;
            nz = -nz;
        }
        if (nx * mx + ny * my + nz * mz >= 0) {
            continue;                                              /* faces away from the eye */
        }
        float n = sqrtf(nx * nx + ny * ny + nz * nz);
        float lit = (nx * lx + ny * ly + nz * lz) / n;
        if (lit < 0) {
            lit = 0;
        }
        face_t *out = &s_faces[s_nfaces++];
        for (int k = 0; k < 4; k++) {
            out->xy[2 * k] = p[q[k]][0];
            out->xy[2 * k + 1] = p[q[k]][1];
        }
        out->colour = gfx_scale(HUES[f], (uint32_t)(70 + 186 * lit));
    }
}

void scene_frame(uint32_t now_ms)
{
    float dt = s_last ? (float)(now_ms - s_last) * 0.001f : 0.0f;
    if (dt > 0.1f) {
        dt = 0.1f;                                     /* a page that slept does not spin the cube away */
    }
    s_last = now_ms;
    /* the angles stay small: sinf past about 201 radians takes a far slower path on the boards, and a float that
     * keeps growing loses the small steps it is given. 20 PI is whole turns of the cube's two axes (1 and 0.7) */
    s_turn += dt * 0.9f * s_way;
    if (s_turn > 20.0f * PI) {
        s_turn -= 20.0f * PI;
    } else if (s_turn < -20.0f * PI) {
        s_turn += 20.0f * PI;
    }
    s_fan += dt * 0.5f;
    if (s_fan > 2.0f * PI) {
        s_fan -= 2.0f * PI;
    }
    s_pulse = 0.5f + 0.5f * sinf(2.0f * PI * (float)(now_ms % 2094u) / 2094.0f);   /* a breath of 2.1 s */
    snprintf(s_clock, sizeof s_clock, "T %u.%u", (unsigned)(now_ms / 1000), (unsigned)(now_ms / 100 % 10));
    cube_frame();
}

void scene_touch(int x, int y, int down)
{
    if (down && !s_finger) {
        s_way = -s_way;                                /* a new tap: the cube turns the other way */
    }
    s_finger = down;
    s_fx = (float)x;
    s_fy = (float)y;
}

/* the background by hand: a row's colour from the table, written straight into the strip */
static void background(canvas_t *cv)
{
    for (int r = 0; r < cv->h; r++) {
        uint32_t *row = cv->px + r * GFX_W, c = s_bg[cv->y0 + r];
        for (int x = 0; x < GFX_W; x++) {
            row[x] = c;
        }
    }
    for (int x = 20; x < GFX_W; x += 20) {             /* whole pixels, faint */
        gfx_vline(cv, x, 0, GFX_H - 1, RGB(120, 150, 200), 18);
    }
    for (int y = 20; y < GFX_H; y += 20) {
        gfx_hline(cv, 0, GFX_W - 1, y, RGB(120, 150, 200), 18);
    }
}

static void boxes(canvas_t *cv)
{
    const int x = (int)(GFX_W * (GFX_ROUND ? 0.10f : 0.05f)), y = (int)(GFX_H * 0.36f), s = (int)(GFX_H * 0.20f);
    gfx_fill(cv, x, y, s, s, RGB(255, 80, 80), 170);
    gfx_fill(cv, x + s / 2, y + s / 3, s, s, RGB(80, 255, 120), 170);
    gfx_fill(cv, x + s / 4, y + s * 2 / 3, s, s, RGB(80, 140, 255), 170);
    micro_text(cv, x, y + s * 5 / 3 + 8, "FILL + MIX", RGB(170, 190, 220), 256, 1);
}

static void shapes(canvas_t *cv)
{
    const float r = GFX_H * 0.16f;
    for (int i = 0; i < 12; i++) {                     /* lines of 1 to 3 pixels, any angle */
        float a = s_fan + (float)i * (PI / 6.0f);
        float w = 1.0f + (float)(i % 3);
        gfx_line(cv, SHAPES_X + cosf(a) * r * 0.45f, SHAPES_Y + sinf(a) * r * 0.45f,
                 SHAPES_X + cosf(a) * r, SHAPES_Y + sinf(a) * r, w, RGB(230, 236, 255), 220);
    }
    gfx_ring(cv, SHAPES_X, SHAPES_Y, r * 1.12f, 2.0f, RGB(90, 200, 255), 256);
    gfx_disc(cv, SHAPES_X, SHAPES_Y, r * 0.32f, RGB(255, 180, 70), 256);
    gfx_glow(cv, SHAPES_X, SHAPES_Y, r * (0.5f + 0.4f * s_pulse), RGB(255, 170, 60), 160);   /* added */
    micro_text(cv, (int)(SHAPES_X - r), (int)(SHAPES_Y + r * 1.12f + 10), "LINE RING DISC", RGB(170, 190, 220), 256, 1);
}

static void cube(canvas_t *cv)
{
    if (!gfx_touches(cv, (int)(CUBE_Y - CUBE_R * 2), (int)(CUBE_Y + CUBE_R * 2))) {
        return;                                        /* nothing of it in this strip */
    }
    for (int f = 0; f < s_nfaces; f++) {
        gfx_poly(cv, s_faces[f].xy, 4, s_faces[f].colour, 256);
    }
    for (int f = 0; f < s_nfaces; f++) {               /* the edges, light, over the faces */
        const float *q = s_faces[f].xy;
        for (int k = 0; k < 4; k++) {
            int j = (k + 1) % 4;
            gfx_line(cv, q[2 * k], q[2 * k + 1], q[2 * j], q[2 * j + 1], 1.2f, RGB(240, 245, 255), 200);
        }
    }
}

void scene_strip(canvas_t *cv)
{
    background(cv);
    if (GFX_ROUND) {                                   /* the corners are not there: the words go down the middle */
        micro_text(cv, (GFX_W - micro_width("BASICS", 2)) / 2, 14, "BASICS", RGB(240, 245, 255), 256, 2);
        micro_text(cv, (GFX_W - micro_width("ONE C CORE: ESP32, PC, WEB", 1)) / 2, 30,
                   "ONE C CORE: ESP32, PC, WEB", RGB(120, 170, 230), 256, 1);
    } else {
        micro_text(cv, 10, 10, "BASICS", RGB(240, 245, 255), 256, 3);
        micro_text(cv, 10, 34, "ONE C CORE: ESP32, PC, WEB", RGB(120, 170, 230), 256, 1);
    }
    boxes(cv);
    shapes(cv);
    cube(cv);
    micro_text(cv, (int)(CUBE_X - CUBE_R), (int)(CUBE_Y + CUBE_R * 1.6f), "TAP: TURN BACK", RGB(170, 190, 220), 256, 1);
    if (GFX_ROUND) {
        micro_text(cv, (GFX_W - micro_width(s_clock, 2)) / 2, 44, s_clock, RGB(250, 210, 90), 256, 2);
    } else {
        micro_text(cv, GFX_W - 10 - micro_width(s_clock, 2), 10, s_clock, RGB(250, 210, 90), 256, 2);
    }
    if (s_finger) {
        gfx_glow(cv, s_fx, s_fy, 22.0f, RGB(90, 200, 255), 200);
        gfx_ring(cv, s_fx, s_fy, 14.0f, 2.0f, RGB(200, 240, 255), 256);
    }
}
