/* tank - the aquarium scene, in two files:
 *   tank.c       the model: the fish, the bubbles, the plants, the food. it moves in fixed ticks
 *                of 10 ms, whatever the frame rate, then once a frame works out every shape the
 *                strips will draw (the look_t below)
 *   tank_draw.c  the strips: only reads what tank.c left, and draws
 * this header is what the two share. sizes are for a 240-row screen and scale with GFX_H */
#pragma once
#include <stdint.h>
#include "gfx.h"

#define PI        3.14159265f
#define SC        ((float)GFX_H / 240.0f)      /* a pixel of the 240-row design on this screen */
#define TICK_MS   10                           /* the model's step */

/* the tank's rows */
#define HOOD_H    ((int)(11 * SC))             /* the lid with its lamp */
#define WATER_Y   ((float)HOOD_H + 7.0f * SC)  /* the surface at rest */
#define SAND_Y    ((float)GFX_H - 34.0f * SC)  /* the sand's top, on average */
#define BASE_Y    (GFX_H - (int)(6 * SC))      /* the stand's edge at the bottom */

enum { TAIL_FORK, TAIL_FAN };
enum { ZONE_TOP, ZONE_MID, ZONE_BED };
enum { MARK_NONE = 0, MARK_STRIPE = 1, MARK_REAR = 2, MARK_BANDS = 4, MARK_SPOTS = 8, MARK_FEELERS = 16 };
enum { MODE_SWIM, MODE_HOVER, MODE_COME, MODE_REST, MODE_GULP };

typedef struct {
    float    len;          /* body length, design pixels */
    float    tall;         /* body height to length */
    uint32_t body, back, belly, fin, mark, mark2;
    uint8_t  marks;        /* MARK_* */
    uint8_t  bands;        /* vertical bands, MARK_BANDS */
    uint8_t  tail;         /* TAIL_* */
    float    tail_len;     /* to the body's length */
    float    dorsal;       /* the fin's height to the body's half height */
    float    dorsal_at;    /* where its tip leans to, 0 nose .. 1 tail */
    float    fin_from;     /* where the fin on its back starts; it runs 0.42 of the body back from there */
    float    anal;
    float    speed;        /* cruising, design pixels a second */
    uint8_t  zone;
    uint8_t  school;       /* swims with its kind */
    uint8_t  count;
} species_t;

#define SPINE     10       /* discs along a body */
#define MAX_FISH  20

typedef struct {
    float    x, y, z;      /* z: 0 at the front glass .. 1 at the back */
    float    vx, vy;       /* pixels a second */
    float    tx, ty, tz;   /* where it swims to */
    float    yaw;          /* 0 facing right .. PI facing left: the turn */
    float    pitch;        /* nose down when > 0 */
    float    phase;        /* the tail's beat */
    float    ox, oy;       /* its place in the school */
    uint32_t until;        /* ms: the end of what it does now */
    uint32_t wake;         /* ms: when a tap reaches it */
    uint8_t  kind;         /* in SPECIES */
    uint8_t  mode;         /* MODE_* */
    uint8_t  lead;         /* the school's leader, its own index if it leads */
    uint8_t  called;       /* a tap is waiting for it */
} fish_t;

/* a fish as the strips draw it, made once a frame */
typedef struct {
    float    bx[SPINE], by[SPINE], br[SPINE];   /* the body: discs along the spine */
    float    upx, upy;                          /* its back's way on the screen */
    float    tail[12];   int ntail;             /* fan: one polygon; fork: two triangles */
    float    tail2[6];
    float    dorsal[6], anal[6], pect[6];
    float    feel[8];                           /* two feelers, MARK_FEELERS */
    float    ex, ey, er;                        /* the eye */
    float    x0, y0, x1, y1;                    /* the box round it all */
    float    facing;                            /* cos(yaw): 1 right, -1 left */
    float    z;                                 /* its depth, for which plants go in front */
    uint32_t body, back, belly, fin, mark, mark2;
    uint8_t  kind;
} look_t;

#define MAX_BUBBLES 56
typedef struct {
    float    x, y, r, x0, vy, seed;
    uint32_t born;
    uint8_t  live;         /* 1 rising, 2 popping at the surface */
    uint8_t  small;        /* from a leaf, not from the stone */
} bubble_t;

#define MAX_FLAKES 24
typedef struct {
    float    x, y, seed;
    uint8_t  live;
    uint8_t  down;         /* lies on the sand */
} flake_t;

#define MAX_BLADES 40
#define BLADE_SEG  9
typedef struct {
    float    x, y;         /* the root */
    float    len, w;       /* length, widest width */
    float    lean;         /* radians from straight up */
    float    sway, seed;
    uint8_t  leaf;         /* 1 a broad leaf (thick in the middle), 0 a ribbon */
    uint8_t  layer;        /* 0 behind the fish, 1 among them, 2 in front */
    uint32_t colour, tip;
} blade_t;

typedef struct {
    float    px[BLADE_SEG + 1], py[BLADE_SEG + 1], pw[BLADE_SEG + 1];
    float    y0, y1;
} blade_look_t;

#define MAX_MOTES 22
typedef struct {
    float    x, y, vx, vy;
} mote_t;

/* what tank.c leaves for the strips each frame */
typedef struct {
    uint32_t     now;                   /* ms */
    float        spin;                  /* a sinking flake's turn, 0 .. 2 PI */
    float        surf[GFX_W];           /* the surface's row at each column */
    float        surf_lo, surf_hi;      /* its highest and lowest */
    float        sand[GFX_W];           /* the sand's top at each column, made once */
    float        sand_lo;
    uint32_t     water[GFX_H];          /* the water's colour at each row */
    float        ray_x[5], ray_w[5], ray_k[5];   /* light from above: where at the surface, how wide, how bright */
    look_t       fish[MAX_FISH];
    uint8_t      order[MAX_FISH];       /* back to front */
    int          nfish;
    blade_look_t blade[MAX_BLADES];
    int          nblades;
    char         temp[12];              /* the thermometer on the lid */
    float        tap_x, tap_y, tap_age; /* the last tap's ring on the glass, age in seconds */
} view_t;

extern const species_t SPECIES[];
extern view_t     g_view;
extern bubble_t   g_bubbles[MAX_BUBBLES];
extern flake_t    g_flakes[MAX_FLAKES];
extern blade_t    g_blades[MAX_BLADES];
extern int        g_nblades;
extern mote_t     g_motes[MAX_MOTES];
extern const float PROFILE[SPINE];     /* a body's half height along it, 0..1 */
float prof_at(float s);                /* the same between the discs */

/* the stones and pebbles, made once */
#define MAX_STONES 24
typedef struct {
    float    x, y, rx, ry;
    uint32_t colour;
    uint8_t  big;
} stone_t;
extern stone_t g_stones[MAX_STONES];
extern int     g_nstones;
extern float   g_air_x;                 /* the air stone */
