/* type: the letters of a screen, as the Air Quality UI sets them. A tile's name, its notes and the small
 * figures are in the HUD font of OWL FLY (MICRO, capitals only, a whole number of times its size); words it
 * cannot write - another alphabet, an accent - are in Cascadia (MEDIUM, SMALL). A tile's number is in
 * Cascadia's figures, the biggest that fits: they are all one width, so a number keeps its columns as it
 * changes, and its point and colon take half a figure's room. */
#pragma once
#include <stdbool.h>

#include "font.h"

/* a line of words made for MICRO, or cut, in bytes */
#define TYPE_LINE 96
typedef char type_line[TYPE_LINE];

/* the words as MICRO writes them: each letter one byte, the degree '*', a middle dot or a dash '-'. False
 * when it cannot write one of them: then they are Cascadia's */
bool type_micro(const char *utf8, type_line out);

/* the words cut at their end with "..." to be no wider than width at scale: the words themselves when they fit */
const char *type_micro_cut(const char *micro, int scale, int width, type_line out);

/* the words in lines no wider than width at scale, at most most: the last is cut when words are left over.
 * Returns how many lines */
int type_micro_wrap(const char *micro, int scale, int width, type_line *lines, int most);

/* the words, without a full stop at their end: a HUD says "WARMING UP", not "WARMING UP." */
void type_no_stop(type_line words);

/* every letter of the words is in the font */
bool type_holds(const font_t *f, const char *utf8);

/* the words cut at their end with "..." to be no wider than width in f */
const char *type_cut(const font_t *f, const char *utf8, int width, type_line out);

/* the height of a figure '0' above the baseline, and a figure's advance */
int type_figure_h(const font_t *f);
int type_figure_w(const font_t *f);

/* a number: figures and . , : - + only, with one figure at least */
bool type_is_number(const char *s);

/* a number's width as num_text sets it: a figure a cell, the point and the colon half a cell, the
 * thousands' comma a third */
int type_number_w(const font_t *f, const char *s);

/* the number with its baseline at base, from x; returns its width */
int type_number(canvas_t *cv, const font_t *f, int x, int base, const char *s, uint32_t c, int a);

/* the biggest of the number fonts whose figures are at most height high and that holds the number in width,
 * and least as well (NULL: none): a tile's numbers keep one size while they change, "5.1" as big as "21.6".
 * The smallest when none does */
const font_t *type_number_font(const char *s, const char *least, int width, int height);

/* the biggest of the number fonts that holds the number, and least, inside a circle of radius r round its middle */
const font_t *type_number_font_round(const char *s, const char *least, float r);

/* the biggest of the word fonts (VAL, LABEL, MEDIUM, SMALL) that holds the words, its capitals at most height
 * high and its line, and least's (NULL: none), no wider than width; the smallest that holds them when none fits */
const font_t *type_words_font(const char *utf8, const char *least, int width, int height);

/* the unit's font beside a number in f: smaller by about the golden section twice */
const font_t *type_unit_font(const font_t *number);

/* the height of a capital of a word font above its baseline */
int type_cap_h(const font_t *f);

/* the words in f with their baseline at base */
void type_words(canvas_t *cv, const font_t *f, int x, int base, const char *utf8, uint32_t c, int a);
