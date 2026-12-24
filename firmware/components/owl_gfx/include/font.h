/* text, two kinds of fonts (OWLOS Flight Radar's core/font.h, MIT: LICENSE-MIT.txt here):
 * MICRO - the 3x5 HUD font from the OWL FLY game (4x6 cell, 1 bit, caps/digits/few signs, int scale),
 *   for instrument text: ring labels, degrees, status lines.
 * AA fonts (fonts/font_*.c) - Cascadia Mono baked to 4 bit coverage by the radar's tools/FontBake, copied
 *   as they are from OWLOS Air Quality UI: a tile's number, the words MICRO cannot write. */
#pragma once
#include "gfx.h"

typedef struct {
    uint16_t cp;            /* Unicode code point */
    uint8_t  w, h;          /* ink box */
    int8_t   xo, yo;        /* offset from pen, yo is from line top */
    uint8_t  adv;           /* pen advance */
    uint8_t  pad;
    uint32_t off;           /* offset in bitmap. rows of ceil(w/2) bytes, high nibble first */
} glyph_t;

typedef struct {
    const glyph_t *glyphs;  /* sorted by cp, for binary search */
    uint16_t       count;
    uint8_t        line_h;  /* line height */
    uint8_t        ascent;  /* baseline, counted from line top */
    const uint8_t *bitmap;
} font_t;

/* OWLOS's letters: Cascadia Mono, as OWLOS Air Quality UI and Flight Radar draw on their glass, its tables
 * copied from the Air Quality UI's core/ as they are (README.md: The fonts). Every figure is one width, so a
 * value keeps its columns while its figures change. Their sizes, a figure's advance and its height:
 *   SMALL    6 px a letter                Latin-1, Cyrillic: a note where MICRO lacks a letter
 *   MEDIUM   8 px a letter, line 14       Latin-1, Cyrillic: a unit, a name MICRO cannot write
 *   LABEL   10 px a letter, line 17       Latin-1, Cyrillic: words a tile shows big
 *   VAL     13 px a letter, '0' 15 high   ASCII and the degree: a value in a small tile, words
 *   BIG     20 px a figure, '0' 24 high   figures . - + : and the degree, C, F
 *   HUD     22 px a figure, '0' 26 high   figures . - + % / : and the degree: a tile's number
 *   HUGE    34 px a figure, '0' 42 high   figures . - + / and the degree
 *   TEMP    50 px a figure, '0' 61 high   figures . - and the degree
 * A slashed 0 fills in at 10 px, so the small figures are MICRO's, whose 0 is plain. */
extern const font_t FONT_SMALL;
extern const font_t FONT_MEDIUM;
extern const font_t FONT_LABEL;
extern const font_t FONT_VAL;
extern const font_t FONT_BIG;
extern const font_t FONT_HUD;
extern const font_t FONT_HUGE;
extern const font_t FONT_TEMP;

// a line's height and the baseline
#define FONT_LINE_H(f) ((int)(f)->line_h)
#define FONT_ASCENT(f) ((int)(f)->ascent)

// next code point from UTF-8 string, bad bytes give '?'
uint32_t utf8_next(const char **s);

// x = pen, y = line top. returns advance in pixels
int font_text(canvas_t *cv, const font_t *f, int x, int y, const char *utf8, uint32_t c, int a);
int font_width(const font_t *f, const char *utf8);
// draws max maxw pixels, a cut string fades out on the right
int font_text_clip(canvas_t *cv, const font_t *f, int x, int y, const char *utf8, uint32_t c, int a, int maxw);
/* words with a rim round them: as if drawn eight times in rc at ra a pixel round where they go, then once
 * over them in c at a. m: size bytes of room for one pass that does it all; NULL or too small, the nine passes */
int font_text_rim(canvas_t *cv, const font_t *f, int x, int y, const char *utf8, uint32_t c, int a, uint32_t rc, int ra,
                  uint8_t *m, int size);
// turned a quarter clockwise, read downwards: x the right edge of its line, the pen from y down. back: its length
int font_text_down(canvas_t *cv, const font_t *f, int x, int y, const char *utf8, uint32_t c);

// MICRO: 3x5 glyph in a 4x6 cell, scale is integer
#define MICRO_ADV 4
#define MICRO_H   6
int micro_text(canvas_t *cv, int x, int y, const char *s, uint32_t c, int a, int scale);
static inline int micro_width(const char *s, int scale)
{
    int n = 0;
    while (*s++) {
        n++;
    }
    return n ? (n * MICRO_ADV - 1) * scale : 0;
}
