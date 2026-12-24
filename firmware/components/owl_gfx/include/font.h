/* text, two kinds of fonts (OWLOS Flight Radar's core/font.h, MIT: LICENSE-MIT.txt here):
 * MICRO - the 3x5 HUD font from the OWL FLY game (4x6 cell, 1 bit, caps/digits/few signs, int scale),
 *   for instrument text: ring labels, degrees, status lines.
 * AA fonts (fonts/font_*.c) - baked from a TTF by firmware/tools/FontBake, 4 bit coverage, for any
 *   UTF-8 the person writes: a controller's name, a value's, its unit. */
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

/* OWLOS's letters: DejaVu Sans Condensed (server/fonts), the faces the server draws its displays in, so a
 * screen the controller draws reads as one the server drew. A font is named by its face and its em in
 * pixels, the size the server sets text at: FONT_BOOK_10 is the server's Book at 10. The words come in
 * every size a tile's small words are (8 to 18), the bigger sizes a step of about a tenth apart. Every
 * figure is as wide as the others, so a value keeps its size and its place while its figures change. The
 * small sizes hold whole alphabets, the big ones what is written that big (firmware/tools/FontBake/BAKE.BAT):
 *   WORDS    Latin-1, Latin Extended-A, Cyrillic, punctuation
 *   LATIN    ASCII, Latin-1, the dashes, the quotes, the euro, the minus
 *   UNITS    ASCII, the degree, the squares, micro, the dashes, the minus
 *   FIGURES  the figures, + , - . / : % and the degree, the dash, the minus */
extern const font_t FONT_BOOK_8;     // WORDS
extern const font_t FONT_BOOK_9;     // WORDS
extern const font_t FONT_BOOK_10;    // WORDS
extern const font_t FONT_BOOK_11;    // WORDS
extern const font_t FONT_BOOK_12;    // WORDS
extern const font_t FONT_BOOK_13;    // WORDS
extern const font_t FONT_BOOK_14;    // WORDS
extern const font_t FONT_BOOK_15;    // WORDS
extern const font_t FONT_BOOK_16;    // WORDS
extern const font_t FONT_BOOK_17;    // WORDS
extern const font_t FONT_BOOK_18;    // WORDS
extern const font_t FONT_BOOK_21;    // UNITS
extern const font_t FONT_BOOK_24;    // UNITS
extern const font_t FONT_BOOK_27;    // UNITS
extern const font_t FONT_BOOK_30;    // UNITS
extern const font_t FONT_BOOK_35;    // UNITS
extern const font_t FONT_BOLD_8;     // WORDS
extern const font_t FONT_BOLD_10;    // WORDS
extern const font_t FONT_BOLD_11;    // WORDS
extern const font_t FONT_BOLD_13;    // WORDS
extern const font_t FONT_BOLD_16;    // WORDS
extern const font_t FONT_BOLD_19;    // WORDS
extern const font_t FONT_BOLD_22;    // LATIN
extern const font_t FONT_BOLD_27;    // UNITS
extern const font_t FONT_BOLD_32;    // UNITS
extern const font_t FONT_BOLD_35;    // FIGURES
extern const font_t FONT_BOLD_38;    // UNITS
extern const font_t FONT_BOLD_42;    // FIGURES
extern const font_t FONT_BOLD_46;    // FIGURES
extern const font_t FONT_BOLD_51;    // FIGURES
extern const font_t FONT_BOLD_58;    // FIGURES
extern const font_t FONT_BOLD_64;    // FIGURES
extern const font_t FONT_BOLD_70;    // FIGURES
extern const font_t FONT_BOLD_80;    // FIGURES
extern const font_t FONT_BOLD_89;    // FIGURES
extern const font_t FONT_BOLD_102;   // FIGURES
extern const font_t FONT_BOLD_115;   // FIGURES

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
