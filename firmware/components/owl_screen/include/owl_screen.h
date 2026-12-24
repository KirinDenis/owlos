/* owl_screen: a dashboard drawn by the controller itself (docs/ARCHITECTURE.md 11.2), tile for tile as the
 * server draws it (server/Owlos.Render: ScreenArt and TileArt), with owl_gfx, in strips of rows.
 *
 * The model is the server's ScreenPicture: the display's size, the dashboard's grid of columns by rows and
 * its tiles, each with its words made already (its value "21.6", unit "°C", foot "Day 20.1 to 22.5 °C"),
 * so the drawing only lays them out. Plan a frame once (owl_screen_plan), then draw each strip of it
 * (owl_screen_strip): a strip only reads the plan, so the strips together are the picture drawn whole. */
#pragma once
#include <stdbool.h>
#include <stdint.h>

#include "gfx.h"

/* what a tile shows (server/Owlos.Domain/TileKind.cs) */
typedef enum {
    OWL_TILE_VALUE = 0,   /* a value as a number with its unit and its age */
    OWL_TILE_GAUGE,       /* a number on a dial between min and max */
    OWL_TILE_GRAPH,       /* a number's history over its span */
    OWL_TILE_SWITCH,      /* a value a person may set: on or off */
    OWL_TILE_TEXT,        /* the title alone: a heading, a note */
    OWL_TILE_CLOCK,       /* the time and the date */
} owl_tile_kind;

/* how a tile looks as its value stands: one colour, one meaning (server/Owlos.Application/Screens/TileLook.cs) */
typedef enum {
    OWL_LOOK_LIVE = 0,    /* the value as its controller says it now */
    OWL_LOOK_STALE,       /* its controller is offline: the last value, dimmed, with its age */
    OWL_LOOK_WAITING,     /* a wish its controller has not carried out yet */
    OWL_LOOK_MISSING,     /* its controller has no such value now, or is gone */
} owl_tile_look;

/* one step of a history: its time in seconds from the start of the tile's span, the average of its
 * readings and their lowest and highest (a bool's: the share of the step it was true, 0 to 1) */
typedef struct {
    int32_t at;
    float avg;
    float min;
    float max;
} owl_point;

/* the most steps one tile's history holds: the server sends a graph 120, a value's day 96 */
#define OWL_SERIES_MAX 160

/* one tile, ready to draw (server/Owlos.Application/Screens/PictureTile.cs). The words are UTF-8 and the
 * caller's own: the tile points at them. An empty word is "", never NULL */
typedef struct {
    owl_tile_kind kind;
    uint8_t x;                  /* its column, from 0 */
    uint8_t y;                  /* its row, from 0 */
    uint8_t w;                  /* how many columns wide */
    uint8_t h;                  /* how many rows high */
    const char *label;          /* the small words at the top; a text tile's title */
    const char *value;          /* the value big: a number ("22.2"), or words ("No motion", "On") */
    const char *unit;           /* the value's unit as it is written ("°C"), after the number */
    const char *unit_code;      /* the unit as the controller says it ("C"): a gauge's ends and a graph's marks */
    const char *foot;           /* a line at the foot: "Day 20.1 to 22.5 °C", "On 23 % of the day" */
    const char *note;           /* beside the label, on the right: a stale value's age ("2 h ago") */
    const char *span;           /* a graph's span in words, beside its label: "1 day" */
    owl_tile_look look;
    int8_t on;                  /* a switch's state: 1 on, 0 off, -1 not a bool */
    bool has_number;            /* a gauge's number, and its ends */
    float number;
    float min;
    float max;
    bool is_bool;               /* the history is a bool's: drawn as columns of the share it was true */
    const owl_point *series;    /* the history, oldest first */
    uint16_t series_n;
    int32_t span_s;             /* the history runs from span_s seconds ago to now */
} owl_tile;

/* the most tiles a screen lays out */
#define OWL_SCREEN_TILES 24

/* what a display shows (server/Owlos.Application/Screens/ScreenPicture.cs) */
typedef struct {
    int w;                      /* the display's pixels */
    int h;
    bool round;                 /* a round glass: the grid in the square inside it */
    bool mono;                  /* one colour: no tile surfaces, the lines as they are */
    int columns;                /* the dashboard's grid */
    int rows;
    const owl_tile *tiles;
    int tile_n;
    int64_t local_now;          /* the time where the display is: seconds since 1970 on its own clock */
} owl_picture;

/* where each tile goes, worked out once a frame */
typedef struct {
    float label;                /* the small words' size, the same in every tile (server's TileSizes) */
    float pad;
    float radius;
    int lone;                   /* the one tile that fills the whole grid, or -1 */
    int tile_n;
    int16_t x0[OWL_SCREEN_TILES];   /* each tile's rectangle, in whole pixels; x1, y1 past its last */
    int16_t y0[OWL_SCREEN_TILES];
    int16_t x1[OWL_SCREEN_TILES];
    int16_t y1[OWL_SCREEN_TILES];
} owl_plan;

void owl_screen_plan(const owl_picture *p, owl_plan *plan);

/* draws the rows of the picture that fall in the strip cv */
void owl_screen_strip(canvas_t *cv, const owl_picture *p, const owl_plan *plan);
