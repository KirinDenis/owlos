/* micro - a 3x5 pixel font in a 4x6 cell, one bit a pixel, capitals, digits and a few signs.
 * 354 bytes for every instrument label a screen needs. a whole number scale makes it bigger.
 * the letters of OWL FLY's cockpit, the DOS flight simulator these projects started from.
 * names in any language want a font baked from a TTF instead (esp32-ui-drawing, fonts-and-font-baking.md) */
#pragma once
#include "gfx.h"

#define MICRO_ADV 4   /* the pen moves 4 pixels a letter, times the scale */
#define MICRO_H   6

/* x, y the top left of the first letter. small letters are written as capitals, '*' is a degree
 * sign. back: the width in pixels */
int micro_text(canvas_t *cv, int x, int y, const char *s, uint32_t c, int a, int scale);
int micro_width(const char *s, int scale);
