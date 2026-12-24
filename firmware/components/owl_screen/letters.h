/* letters: text on a screen as the server sets it (server/Owlos.Render/Letters.cs): a face at a size, a
 * text's width, a text cut to a width with an ellipsis, words wrapped in lines, a text set down on its
 * baseline. The server draws a face at any size; the controller has the sizes owl_gfx baked (font.h), so a
 * size here is the biggest baked one not larger than it that holds every letter of the text. */
#pragma once
#include <stdbool.h>

#include "font.h"

typedef enum {
    FACE_BOOK = 0,   /* the words: a label, a unit, a date */
    FACE_BOLD,       /* what a tile is for: its value, the time, a title */
} letters_face;

typedef enum {
    ALIGN_LEFT = 0,
    ALIGN_CENTRE,
    ALIGN_RIGHT,
} letters_align;

/* a cut or wrapped line's room, in bytes */
#define LETTERS_LINE 96
typedef char letters_line[LETTERS_LINE];

/* the font of the face for a size (an em in pixels, as the server's): the biggest baked one up to it that
 * holds every letter of text (NULL: any); below the smallest, the smallest */
const font_t *letters_font(letters_face face, float size, const char *text);

/* the same, and no wider than width: one smaller, as long as the text does not fit */
const font_t *letters_font_within(letters_face face, float size, const char *text, int width);

/* the size at which the text is width wide, no more than max (the server's FitWidth) */
float letters_fit(letters_face face, const char *text, float width, float max);

/* the text's width in ems of the face: what the server measures at a size of 100, over 100 */
float letters_per_em(letters_face face, const char *text);

/* the next size of the face down from f that holds the text, or f itself when there is none */
const font_t *letters_smaller(letters_face face, const font_t *f, const char *text);

float letters_em(const font_t *f);       /* the font's em, in pixels */
int letters_cap(const font_t *f);        /* a capital's height above the baseline */
int letters_descent(const font_t *f);    /* how far letters reach under it */
int letters_width(const font_t *f, const char *text);

/* the text cut at its end with an ellipsis to fit width: the text itself when it fits, else written into out */
const char *letters_cut(const font_t *f, const char *text, int width, letters_line out);

/* the words in lines no wider than width, most of them at most: the last is cut when words are left over.
 * Returns how many lines */
int letters_wrap(const font_t *f, const char *text, int width, letters_line *lines, int most);

/* sets the text down with its baseline at baseline: x is its left, its middle or its right */
void letters_draw(canvas_t *cv, const font_t *f, const char *text, float x, float baseline, uint32_t colour,
                  letters_align align);
