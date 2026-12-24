/* tiles: one tile of a screen drawn in its rectangle as the server draws it (server/Owlos.Render/TileArt.cs):
 * the label small and quiet at the top (a stale value's age on its right), then what its kind shows, and a
 * line of words at the foot. What has no room is left out (the foot first, then the day), never squeezed */
#pragma once
#include <stdbool.h>

#include "owl_screen.h"

/* the picture's colours, each with one meaning (server/Owlos.Render/Ink.cs) */
typedef struct {
    bool mono;
    uint32_t back;      /* behind everything */
    uint32_t tile;      /* a tile's surface */
    uint32_t text;      /* what a tile is for */
    uint32_t muted;     /* the words round it; a stale value */
    uint32_t grid;      /* a graph's lines, a switch's track when off, a gauge's empty arc */
    uint32_t series;    /* a value's line, a switch on, a gauge filled */
    uint32_t band;      /* a value's lowest to highest under its line */
    int band_alpha;     /* 0 to 256 */
} tiles_ink;

extern const tiles_ink TILES_COLOUR;
extern const tiles_ink TILES_MONO;

/* what every tile of a screen shares, and the one being drawn */
typedef struct {
    canvas_t *cv;               /* the strip, cut to the tile's rows */
    const owl_picture *picture;
    const tiles_ink *ink;
    bool alone;                 /* the one tile on the whole grid */
    bool centred;               /* alone on a round display: its words on the middle line, as on a watch */
    float label;                /* the small words' size */
    float pad;
    float radius;
} tiles_art;

void tiles_draw(const tiles_art *art, const owl_tile *t, float x0, float y0, float x1, float y1);
