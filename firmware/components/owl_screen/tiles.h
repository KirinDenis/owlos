/* tiles: one tile of a screen drawn in its cell, in the Air Quality UI's look (README.md). Its name small at the
 * top in the HUD font, a note on the right of it (a stale value's age, a graph's span, a unit that has no room
 * beside its number), then what its kind shows, its number standing on the golden line, and a line of words at
 * the foot. What has no room is left out (the foot first, then the day), never squeezed. */
#pragma once
#include <stdbool.h>

#include "look.h"

/* what every tile of a screen shares */
typedef struct {
    canvas_t *cv;               /* the strip, cut to the tile's rows and the free ones under it */
    const owl_picture *picture;
    const look_ink *ink;
    bool lone;                  /* the one tile on the whole grid */
    bool centred;               /* lone on a round display: its words on the middle line, as on a watch */
    bool band;                  /* the screen's band says the link, so the clock does not */
    int pad;
    int title;                  /* MICRO's scale for the names: 1 or 2 */
} tiles_art;

/* a tile's cell in whole pixels, and the rows free under it */
typedef struct {
    int x;
    int y;
    int w;
    int h;
    int below;
} tiles_cell;

void tiles_draw(const tiles_art *art, const owl_tile *t, tiles_cell c);
