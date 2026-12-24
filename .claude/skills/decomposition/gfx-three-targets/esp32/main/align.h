/* the touch alignment: five crosses, a finger on each, and from then on the touch chip's numbers
 * become screen pixels. a resistive panel (the CYD's) needs it, each sits a little differently on
 * its glass; on the round board it finds out how the touch chip's axes lie against the picture.
 * it is drawn by the same renderer, over the scene, which goes on behind a dark veil */
#pragma once
#include <stdint.h>
#include "gfx.h"

typedef struct {
    float a, b, c;                    /* x = a rx + b ry + c */
    float d, e, f;                    /* y = d rx + e ry + f */
} align_t;

void align_start(void);
int align_active(void);
/* every frame while it is active, the touch as it reads: down, the chip's numbers. 1 once the
 * fifth cross is in and *out holds the new alignment */
int align_touch(int down, int rx, int ry, uint32_t now_ms, align_t *out);
/* over the scene's strip: the veil, the cross, the words. reads only, either core may draw it */
void align_strip(canvas_t *cv);
/* the chip's numbers to the screen's pixels */
void align_apply(const align_t *a, int rx, int ry, int *x, int *y);
/* is this a usable alignment, or junk from a blank memory */
int align_sane(const align_t *a);
