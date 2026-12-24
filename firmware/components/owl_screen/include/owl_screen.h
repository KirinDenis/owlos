/* owl_screen: a dashboard drawn by the controller itself (docs/ARCHITECTURE.md 11.2), and by the server with the
 * same C (server/native), so a screen looks the same wherever it is drawn. The look is OWLOS Air Quality UI's and
 * Flight Radar's: a dark glass with a faint grid, each tile a plate with two corners lit, its name in the HUD font
 * of OWL FLY, its number in Cascadia standing on the golden line, a gauge a round HUD, a history a line with a
 * glow under it. Drawn with owl_gfx, in strips of rows.
 *
 * The model is the server's ScreenPicture: the display's size, the dashboard's grid of columns by rows and its
 * tiles, each with its words made already (its value "21.6", unit "°C", foot "Day 20.1 to 22.5 °C"), so the
 * drawing only lays them out. Plan a frame once (owl_screen_plan), then draw each strip of it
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
    OWL_LOOK_MISSING,     /* its controller has no such value now, or is gone: the foot says why */
    OWL_LOOK_PENDING,     /* its value is on its way: a sensor warming up or starting, a value or a history the
                             server is still to send. The foot says which, in amber; a number it has is dimmed */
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
    const char *label;          /* its name, at the top; a text tile's title */
    const char *value;          /* the value big: a number ("22.2"), or words ("No motion", "On") */
    const char *unit;           /* the value's unit as it is written ("°C"), after the number */
    const char *unit_code;      /* the unit as the controller says it ("C"): a gauge's ends and a graph's marks */
    const char *foot;           /* a line at the foot: "Day 20.1 to 22.5 °C", "On 23 % of the day" */
    const char *note;           /* beside the name, on the right: a stale value's age ("2 h ago") */
    const char *span;           /* a graph's span in words, beside its name: "1 day" */
    owl_tile_look look;
    int8_t on;                  /* a switch's state: 1 on, 0 off, -1 not a bool */
    bool has_number;            /* a gauge's number, and its ends */
    float number;
    float min;
    float max;
    bool is_bool;               /* the history is a bool's: drawn as columns of the share it was true */
    const owl_point *series;    /* the history, oldest first */
    uint16_t series_n;
    int32_t span_s;             /* the history runs from span_s seconds before its end to its end */
    int32_t late_s;             /* its end, this many seconds before now (0: now). A controller's own screen has the
                                   server's history in whole steps: drawn that much to the left, its first steps gone */
} owl_tile;

/* the most tiles a screen lays out */
#define OWL_SCREEN_TILES 24

/* the widest display a screen is drawn for (catalog/drivers.json: 480) */
#define OWL_SCREEN_MAX_W 480

/* the link to the server, as the top of a screen shows it */
typedef enum {
    OWL_LINK_NONE = 0,          /* not shown */
    OWL_LINK_ONLINE,            /* in a session with the server */
    OWL_LINK_OFFLINE,           /* not: "CONNECTING" before the server has said the time, "OFFLINE" after */
} owl_link_state;

/* the palettes: every colour has one meaning in each (owl_screen/look.c) */
typedef enum {
    OWL_THEME_ARCTIC = 0,       /* the Air Quality UI's: cyan on a deep blue */
    OWL_THEME_NIGHT,            /* warm and dark, no blue at all: a display that stays on in a bedroom */
} owl_theme;

/* what a display shows (server/Owlos.Application/Screens/ScreenPicture.cs) */
typedef struct {
    int w;                      /* the display's pixels */
    int h;
    bool round;                 /* a round glass: the grid in the square inside it */
    bool mono;                  /* one colour: lines and letters lit or dark, no glass */
    int columns;                /* the dashboard's grid */
    int rows;
    const owl_tile *tiles;
    int tile_n;
    int64_t local_now;          /* the time where the display is: seconds since 1970 on its own clock; OWL_NO_TIME */
    const char *name;           /* the dashboard's name, at the top of the screen; NULL or "": none */
    owl_link_state link;
    owl_theme theme;
    bool has_offset;            /* the display's clock is known as an offset from UTC: the clock says its zone */
    int32_t offset_s;           /* seconds east of UTC */
} owl_picture;

/* no time known yet (no server has said it since the controller started): the clock shows none */
#define OWL_NO_TIME INT64_MIN

/* where each tile goes and the sizes they share, worked out once a frame */
typedef struct {
    int pad;                    /* round a tile's words */
    int title;                  /* the scale a tile's name is written at in the HUD font: 1 or 2 */
    int band;                   /* the rows of the band at the top (the dashboard's name, the link); 0 none */
    int lone;                   /* the one tile that fills the whole grid, or -1 */
    int tile_n;
    int16_t x0[OWL_SCREEN_TILES];   /* each tile's rectangle, in whole pixels; x1, y1 past its last */
    int16_t y0[OWL_SCREEN_TILES];
    int16_t x1[OWL_SCREEN_TILES];
    int16_t y1[OWL_SCREEN_TILES];
    int8_t below[OWL_SCREEN_TILES]; /* the rows free under each tile: a gauge's ring may pass its edge into them */
} owl_plan;

void owl_screen_plan(const owl_picture *p, owl_plan *plan);

/* where cells x, y of the grid stand on the glass, w by h of them, as owl_screen_plan places a tile there:
 * x0 y0 x1 y1 in whole pixels, x1 and y1 past the last. The panel's screen editor lays its marks on them */
void owl_screen_cell(const owl_picture *p, int x, int y, int w, int h, int16_t out[4]);

/* draws the rows of the picture that fall in the strip cv */
void owl_screen_strip(canvas_t *cv, const owl_picture *p, const owl_plan *plan);
