/* gfx - the strip renderer of OWLOS Flight Radar (its core/gfx.h, MIT: LICENSE-MIT.txt here), for any
 * RGB565 panel. A 320x240 frame is 153600 bytes and the biggest free block after WiFi is ~110 KB (no
 * PSRAM), so a screen is drawn once per strip of rows in 0x00RRGGBB, then dithered to 565 and sent by
 * DMA. 8 bit channels and the dither keep dark gradients from banding. Every primitive clips to the
 * strip and to the screen's width.
 *
 * What OWLOS changed (README.md): the screen's width is the canvas's own (canvas_t.w), not the build's,
 * so one controller can drive two displays of two sizes; none of the radar's scaled glass, moving layer
 * or e-paper. */
#pragma once
#include <stdint.h>

/* hot loops go to IRAM on the ESP32: a frame runs all this code over every strip, and every flash
 * cache miss costs microseconds. Not on the S2, whose one RAM is code and data both and has no room */
#ifdef ESP_PLATFORM
#include "sdkconfig.h"
#include "esp_attr.h"
#endif
#if defined(ESP_PLATFORM) && !defined(CONFIG_IDF_TARGET_ESP32S2)
#define GFX_HOT  IRAM_ATTR
#define GFX_DATA DRAM_ATTR
#else
#define GFX_HOT
#define GFX_DATA
#endif

/* the ESP32-C3 and C6 (RISC-V, no F extension) have no floating point unit: a float costs tens of
 * cycles there, so the busiest loops take a whole number way. the ESP32's float is quicker */
#ifndef GFX_SOFT_FLOAT                // the PC preview may set it, to see the C3's way drawn
#if defined(__riscv) && !defined(__riscv_flen)
#define GFX_SOFT_FLOAT 1
#else
#define GFX_SOFT_FLOAT 0
#endif
#endif

typedef struct {
    uint32_t *px;   /* w * h pixels, 0x00RRGGBB, row by row */
    int y0;         /* the strip's first row on the screen */
    int h;          /* its rows */
    int w;          /* the screen's width: every row of the strip is that many pixels */
} canvas_t;

#define RGB(r, g, b) ((uint32_t)((((r) & 255) << 16) | (((g) & 255) << 8) | ((b) & 255)))

// alpha is 0..256 everywhere (256 = opaque) so >> 8 is exact
static inline uint32_t gfx_mix(uint32_t d, uint32_t s, uint32_t a)
{
    uint32_t ia = 256 - a;
    uint32_t rb = ((s & 0xFF00FFu) * a + (d & 0xFF00FFu) * ia) >> 8;
    uint32_t g  = ((s & 0x00FF00u) * a + (d & 0x00FF00u) * ia) >> 8;
    return (rb & 0xFF00FFu) | (g & 0x00FF00u);
}

static inline uint32_t gfx_scale(uint32_t c, uint32_t a)
{
    return ((((c & 0xFF00FFu) * a) >> 8) & 0xFF00FFu) | ((((c & 0x00FF00u) * a) >> 8) & 0x00FF00u);
}

// saturating add per channel, light stops at 255 and never wraps to black
static inline uint32_t gfx_add(uint32_t d, uint32_t s)
{
    /* branchless: add low 7 bits of each channel, put the top bit back with xor,
     * then every channel that carried out gets filled with 0xFF */
    uint32_t t = (d & 0x7F7F7Fu) + (s & 0x7F7F7Fu);
    uint32_t sum = t ^ ((d ^ s) & 0x808080u);
    uint32_t ovf = ((d & s) | ((d | s) & t)) & 0x808080u;
    return sum | ((ovf >> 7) * 0xFFu);
}

/* fast sqrt for anti-aliasing: inverse root guess + one Newton step, ~0.2% off,
 * plenty for AA. ESP32 has no sqrt instruction and AA shapes need one per pixel */
static inline float gfx_sqrt(float x)
{
    if (x <= 0.0f) {
        return 0.0f;
    }
    union { float f; uint32_t i; } u;
    u.f = x;
    u.i = 0x5f3759dfu - (u.i >> 1);
    float y = u.f;
    y = y * (1.5f - 0.5f * x * y * y);
    return x * y;
}

// pointer to row y of the screen, or 0 if it is not in this strip
static inline uint32_t *gfx_row(const canvas_t *cv, int y)
{
    int r = y - cv->y0;
    return (r >= 0 && r < cv->h) ? cv->px + r * cv->w : 0;
}

// is any of the rows ya..yb inside this strip?
static inline int gfx_touches(const canvas_t *cv, int ya, int yb)
{
    return yb >= cv->y0 && ya < cv->y0 + cv->h;
}

// the rows ya..yb of a strip as a canvas of their own: what is drawn on it stops there. 0: none here
static inline int gfx_sub(const canvas_t *cv, int ya, int yb, canvas_t *out)
{
    int a = ya, b = yb;
    if (a < cv->y0) {
        a = cv->y0;
    }
    if (b > cv->y0 + cv->h - 1) {
        b = cv->y0 + cv->h - 1;
    }
    if (a > b) {
        return 0;
    }
    *out = (canvas_t){ cv->px + (a - cv->y0) * cv->w, a, b - a + 1, cv->w };
    return 1;
}

void gfx_fill(canvas_t *cv, int x, int y, int w, int h, uint32_t c, int a);
void gfx_hline(canvas_t *cv, int x0, int x1, int y, uint32_t c, int a);
void gfx_vline(canvas_t *cv, int x, int y0, int y1, uint32_t c, int a);
void gfx_hatch(canvas_t *cv, int x, int y, int w, int h, uint32_t c, int a);

/* --- anti-aliased, float coords at pixel centres --- */
void gfx_line(canvas_t *cv, float x0, float y0, float x1, float y1, float w, uint32_t c, int a);
/* a piece of a polyline: gfx_line with its ends cut square and the far one open. the pieces of a line drawn faint
 * meet edge to edge, where round ends would overlap and leave a bead at every joint */
void gfx_seg(canvas_t *cv, float x0, float y0, float x1, float y1, float w, uint32_t c, int a);
/* a glowing line is drawn as several, the widest faintest, the thinnest brighter and in a hotter colour. one by one,
 * every pixel round it is walked once a pass. a halo is what they leave on a pixel at each distance from the line's
 * middle, the passes laid one over another as they would have been: worked out once, then the line is walked once.
 * np passes, widest first, each its width (as gfx_line's w) and alpha (0..255); from pass hot on, in the hot colour,
 * laid over the rest */
#define GFX_HALO_N      384            /* 1/16 px steps out from the line's middle: 24 px */
#define GFX_HALO_PASSES 6
typedef struct {
    int n, nc, nh;                     /* steps out to where nothing is left: of either, of the colour, of the hot */
    uint8_t c[GFX_HALO_N], h[GFX_HALO_N];   /* the colour's alpha and the hot colour's laid over it, at each step */
} gfx_halo_t;
void gfx_halo(gfx_halo_t *H, int np, const float *w, const int *a, int hot);
/* a piece of a line in its halo. round: its ends round, as gfx_line; 0: cut, the far one open, as gfx_seg.
 * part: 1 the colour, 2 the hot colour, 3 both (a polyline's pieces: each whole in turn, as passes per piece were).
 * cut, with round 0: where its two ends are cut, each a line through the end square to the unit vector given
 * (start x, y, end x, y), both pointing on along the line. a polyline's joint cut on the line halfway between its
 * two pieces' ways belongs to exactly one of them. NULL: cut square */
void gfx_seg_halo(canvas_t *cv, float x0, float y0, float x1, float y1, const gfx_halo_t *H, uint32_t c, uint32_t hot,
                  int round, int part, const float *cut);
void gfx_ring_halo(canvas_t *cv, float cx, float cy, float r, const gfx_halo_t *H, uint32_t c, uint32_t hot);
void gfx_ring(canvas_t *cv, float cx, float cy, float r, float w, uint32_t c, int a);
void gfx_disc(canvas_t *cv, float cx, float cy, float r, uint32_t c, int a);
void gfx_glow(canvas_t *cv, float cx, float cy, float r, uint32_t c, int a);   /* additive */
void gfx_dot(canvas_t *cv, float x, float y, uint32_t c, int a);   /* a point, shared over 2x2 pixels */
uint32_t gfx_isqrt(uint32_t v);                                     /* whole number square root */
void gfx_tri(canvas_t *cv, float x0, float y0, float x1, float y1, float x2, float y2,
             uint32_t c, int a);
// convex polygon, xy = x0,y0,x1,y1.. (3..12 corners, either winding)
void gfx_poly(canvas_t *cv, const float *xy, int n, uint32_t c, int a);
// arc as a polyline. degrees, 0 = up, clockwise
void gfx_arc(canvas_t *cv, float cx, float cy, float r, float deg0, float deg1, float w,
             uint32_t c, int a);

/* an annular sector, anti-aliased on all four edges: radii r0..r1, degrees d0..d1 (0 = up, clockwise, d1 > d0, a
 * span of 360 or more is the whole ring). OWLOS Air Quality UI's (README.md). The effects come in fx (NULL = none):
 *   fade    alpha rises along the arc from (1 - fade) at d0 to 1 at d1: a comet tail. negative: bright at d0
 *   add     light is added (glows), not mixed
 *   dashes  > 0: so many dashes around the full circle, duty of them lit, turned by phase degrees
 *   glint   a brighter spot at that angle, glint_w degrees wide, glint_gain times brighter at its middle;
 *           glint_w 0 = none */
typedef struct {
    float fade;
    int   add;
    int   dashes;
    float duty, phase;
    float glint, glint_w, glint_gain;
} sector_fx_t;
void gfx_sector(canvas_t *cv, float cx, float cy, float r0, float r1, float d0, float d1,
                uint32_t c, int a, const sector_fx_t *fx);
// sin and cos of degrees, 0 = up the way gfx_sector counts: x = sin, y = -cos
void gfx_sincos(float deg, float *s, float *c);

/* dither the strip to RGB565 into out (w * h of them). swap: high byte first, as the SPI panels want;
 * 0: the chip's own order, as the RGB bus reads it */
void gfx_pack565(const canvas_t *cv, uint16_t *out, int swap);

/* a one-colour panel (an SSD1306) lights a pixel of this 5-6-5 colour when its light - red and blue twice,
 * green once: 187 at most - is half of that or more. The panel's driver and the panel's twin go by it */
static inline int gfx_lit565(uint16_t c)
{
    return ((c >> 11) & 31) * 2 + ((c >> 5) & 63) + (c & 31) * 2 >= 94;
}
