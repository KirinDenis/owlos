/* gfx - a strip renderer: the same C draws on an ESP32's screen, on a PC into PNG files and in a
 * web page. it never touches hardware: a target hands it a strip of rows to draw into and takes
 * the pixels away afterwards.
 *
 * why strips: a 320x240 frame is 153,600 bytes in RGB565, and a classic ESP32 has no PSRAM and
 * about 110 KB in its biggest free block once WiFi runs. so the scene is drawn again for each strip
 * of rows (24 rows on the 2.8" CYD, ten strips a frame) into a small 0x00RRGGBB buffer, then
 * dithered to 565 and sent by DMA while the next strip is drawn. 8 bits a channel plus the dither
 * keep dark gradients from banding.
 *
 * every call below clips to the strip, so a scene draws everything into every strip and the rows
 * outside cost almost nothing. coordinates are always the screen's, a strip is only a window.
 * cut from OWLOS Flight Radar's core/gfx.c (MIT licence) */
#pragma once
#include <stdint.h>

/* the screen's size, set by the build (-DGFX_W=320 -DGFX_H=240). the default is the 2.8" CYD */
#ifndef GFX_W
#define GFX_W 320
#endif
#ifndef GFX_H
#define GFX_H 240
#endif

/* a round screen (the 1.28" GC9A01 is 240x240 with only the circle there): the square's corners are
 * not seen, so a scene keeps its words inside the circle. set by the build, 0 on a rectangle */
#ifndef GFX_ROUND
#define GFX_ROUND 0
#endif

/* hot loops go to IRAM on the ESP32: a frame runs this code ten times over, and every flash
 * cache miss costs microseconds. on the PC and in the browser these are nothing */
#ifdef ESP_PLATFORM
#include "esp_attr.h"
#define GFX_HOT  IRAM_ATTR
#define GFX_DATA DRAM_ATTR
#else
#define GFX_HOT
#define GFX_DATA
#endif

/* the ESP32-C3 (RISC-V without the F extension) has no floating point unit: a float costs tens of
 * cycles there, so the busiest loops take a whole number way. the ESP32's and the S3's float is quick */
#ifndef GFX_SOFT_FLOAT                     /* a PC build may set it, to see the C3's way drawn */
#if defined(__riscv) && !defined(__riscv_flen)
#define GFX_SOFT_FLOAT 1
#else
#define GFX_SOFT_FLOAT 0
#endif
#endif

typedef struct {
    uint32_t *px;   /* GFX_W * h pixels, 0x00RRGGBB, row by row */
    int y0;         /* the first screen row of the strip */
    int h;          /* rows in the strip */
} canvas_t;

#define RGB(r, g, b) ((uint32_t)((((r) & 255) << 16) | (((g) & 255) << 8) | ((b) & 255)))

/* alpha is 0..256 everywhere (256 = opaque), so >> 8 is exact */
static inline uint32_t gfx_mix(uint32_t d, uint32_t s, uint32_t a)
{
    uint32_t ia = 256 - a;
    uint32_t rb = ((s & 0xFF00FFu) * a + (d & 0xFF00FFu) * ia) >> 8;
    uint32_t g  = ((s & 0x00FF00u) * a + (d & 0x00FF00u) * ia) >> 8;
    return (rb & 0xFF00FFu) | (g & 0x00FF00u);
}

/* a colour made darker: a 256 keeps it, 0 is black */
static inline uint32_t gfx_scale(uint32_t c, uint32_t a)
{
    return ((((c & 0xFF00FFu) * a) >> 8) & 0xFF00FFu) | ((((c & 0x00FF00u) * a) >> 8) & 0x00FF00u);
}

/* light is added, paint is mixed: a saturating add per channel, it stops at 255 and never wraps
 * to black. branchless: add the low 7 bits of each channel, put the top bit back with xor, then
 * every channel that carried out is filled with 0xFF */
static inline uint32_t gfx_add(uint32_t d, uint32_t s)
{
    uint32_t t = (d & 0x7F7F7Fu) + (s & 0x7F7F7Fu);
    uint32_t sum = t ^ ((d ^ s) & 0x808080u);
    uint32_t ovf = ((d & s) | ((d | s) & t)) & 0x808080u;
    return sum | ((ovf >> 7) * 0xFFu);
}

/* a fast square root for the edges: an inverse root guess and one Newton step, about 0.2% off,
 * plenty for anti-aliasing. the ESP32 has no square root instruction */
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

/* row y of the screen, or 0 when it is not in this strip. for code that walks pixels by hand */
static inline uint32_t *gfx_row(const canvas_t *cv, int y)
{
    int r = y - cv->y0;
    return (r >= 0 && r < cv->h) ? cv->px + r * GFX_W : 0;
}

/* is any of the rows ya..yb in this strip? a scene skips what is not */
static inline int gfx_touches(const canvas_t *cv, int ya, int yb)
{
    return yb >= cv->y0 && ya < cv->y0 + cv->h;
}

/* whole pixels */
void gfx_fill(canvas_t *cv, int x, int y, int w, int h, uint32_t c, int a);
void gfx_hline(canvas_t *cv, int x0, int x1, int y, uint32_t c, int a);
void gfx_vline(canvas_t *cv, int x, int y0, int y1, uint32_t c, int a);

/* anti-aliased, float coordinates at the pixels' centres. the coverage of a pixel is its distance
 * to the shape's edge: 1 px of soft edge, no supersampling */
void gfx_line(canvas_t *cv, float x0, float y0, float x1, float y1, float w, uint32_t c, int a);
void gfx_ring(canvas_t *cv, float cx, float cy, float r, float w, uint32_t c, int a);
void gfx_disc(canvas_t *cv, float cx, float cy, float r, uint32_t c, int a);
void gfx_glow(canvas_t *cv, float cx, float cy, float r, uint32_t c, int a);   /* light: added */
void gfx_dot(canvas_t *cv, float x, float y, uint32_t c, int a);   /* a point shared over 2x2 pixels */
void gfx_tri(canvas_t *cv, float x0, float y0, float x1, float y1, float x2, float y2, uint32_t c, int a);
/* a convex polygon, xy = x0,y0,x1,y1.. (3..12 corners, either winding) */
void gfx_poly(canvas_t *cv, const float *xy, int n, uint32_t c, int a);
/* an arc as a polyline. degrees, 0 = up, clockwise */
void gfx_arc(canvas_t *cv, float cx, float cy, float r, float deg0, float deg1, float w, uint32_t c, int a);
uint32_t gfx_isqrt(uint32_t v);                                     /* a whole number square root */

/* the strip leaves the renderer. for a panel: RGB565 with a 4x4 ordered dither, the bytes
 * swapped (swap 1) as SPI panels want them, or in the chip's own order (swap 0) for an RGB bus.
 * for a PC or a page: bytes R G B A, what a PNG and a canvas take */
void gfx_pack565(const canvas_t *cv, uint16_t *out, int swap);
void gfx_rgba(const canvas_t *cv, uint8_t *out);
