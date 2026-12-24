/* owl_built: a screen built into the firmware (docs/ARCHITECTURE.md 11.2, 11.4; docs/PROTOCOL.md 8). Its
 * layout - the grid, each tile's kind and place - is built in, and its CRC32 is the screen's key; its
 * settings - the dashboard's name, each tile's title, the value it shows, a gauge's ends, a graph's span, the
 * display's clock -
 * come from the server as the wiring does. owl_built_picture makes owl_screen's picture of it from the
 * values as they stand, with no network: the controller's own values at once, the others and the histories
 * when the server sends them (8.2, 8.3). Plain C with no hardware: the board, the PC board (firmware/pc) and
 * the panel's twin build it. */
#pragma once
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#include "owl_node.h"
#include "owl_screen.h"

#define OWL_BUILT_TITLE 63      /* the longest title kept, in bytes (the server's BuiltScreens.MaxTitle) */
#define OWL_BUILT_ID 32         /* the longest device id or value name */

/* where a tile's value comes from (the server's TileSource) */
enum {
    OWL_SOURCE_NONE = 0,        /* no value: a clock, a text */
    OWL_SOURCE_OWN = 1,         /* a value of this controller: shown at once */
    OWL_SOURCE_OTHER = 2,       /* a value of another controller: the server sends it */
};

typedef struct {
    owl_tile_kind kind;         /* the layout's: built */
    uint8_t x;
    uint8_t y;
    uint8_t w;
    uint8_t h;
    char title[OWL_BUILT_TITLE + 1];   /* the settings': sent */
    uint8_t source;
    char device[OWL_BUILT_ID + 1];
    char name[OWL_BUILT_ID + 1];
    float min;
    float max;
    uint16_t hours;
} owl_built_tile;

typedef struct {
    char device[OWL_BUILT_ID + 1];     /* the display's id in the wiring */
    uint8_t columns;
    uint8_t rows;
    int tile_n;
    owl_built_tile tiles[OWL_SCREEN_TILES];
    uint32_t key;               /* the CRC32 of the layout's bytes */
    uint32_t settings_crc;      /* the CRC32 of the settings' bytes it runs */
    int32_t offset;             /* the display's clock: seconds east of UTC */
    uint64_t change_ms;         /* ... until then (Unix ms; 0: no change known) */
    int32_t after;              /* ... and from then on */
    char name[OWL_BUILT_TITLE + 1];    /* the dashboard's name, at the top of the screen */
} owl_built_screen;

/* The layout's bytes into s, its settings cleared; *used: how many bytes the layout took. False when they
 * are not a layout a controller draws. */
bool owl_built_layout(owl_built_screen *s, const uint8_t *bytes, size_t n, size_t *used);

/* New settings for s's layout: OWL_DONE_KEPT, or OWL_DONE_UNUSABLE when they are another layout's (another
 * key, another count of tiles) or do not read - then s keeps the settings it had. */
uint8_t owl_built_settings(owl_built_screen *s, const uint8_t *bytes, size_t n);

/* A screen as a build holds it: its layout, then its first settings. */
bool owl_built_from(owl_built_screen *s, const uint8_t *blob, size_t n);

/* The time on the display's clock, in seconds since 1970, at this moment in Unix ms. */
int64_t owl_built_local(const owl_built_screen *s, int64_t utc_ms);

/* The display's clock's offset from UTC at this moment in Unix ms, in seconds east. */
int32_t owl_built_offset(const owl_built_screen *s, int64_t utc_ms);

/* a tile's own value as the controller knows it now */
typedef struct {
    bool known;                 /* it has this value: its device is in the wiring it runs */
    uint8_t type;               /* OWL_TEXT, OWL_INT, OWL_FLOAT, OWL_BOOL */
    const char *unit;           /* as the controller says it: "C" */
    double number;              /* an int's, a float's; a bool's 1 or 0 */
    const char *text;           /* a text's */
    int32_t age_s;              /* since its device's last reading came; -1: none came yet */
    const char *state;          /* its device's state: "ok", "warming_up", "no_answer"...; NULL: none */
} owl_built_value;

/* how another controller's value stands, as the server says it (its OtherState) */
enum {
    OWL_OTHER_LIVE = 0,         /* its controller is online: the value as it reported it last */
    OWL_OTHER_OFFLINE = 1,      /* its controller is offline: its last value, as old as it is */
    OWL_OTHER_WAITING = 2,      /* a person's wish waits for its controller */
    OWL_OTHER_NO_CONTROLLER = 3,    /* the tile's controller is no longer here */
    OWL_OTHER_NO_VALUE = 4,     /* its controller has no such value now */
};

/* another controller's value on a tile, as the server sent it (docs/PROTOCOL.md 8.2) */
typedef struct {
    bool known;                 /* the server sent one for this tile */
    uint8_t state;              /* OWL_OTHER_LIVE ... */
    uint8_t type;               /* OWL_TEXT, OWL_INT, OWL_FLOAT, OWL_BOOL */
    char name[OWL_BUILT_ID + 1];    /* the value's name: a bool's words are by it */
    char unit[OWL_BUILT_ID + 1];    /* as its controller says it: "C" */
    char text[40];              /* a text's, cut at a letter */
    double number;              /* an int's, a float's; a bool's 1 or 0 */
    int64_t at_ms;              /* an offline controller's: when it reported it, Unix ms; else 0 */
} owl_built_other;

/* a tile's history, as the server sent it (docs/PROTOCOL.md 8.3): its steps are points[first] on */
typedef struct {
    bool known;
    bool is_bool;               /* a bool's: each step's average is the share of it the bool was true */
    int32_t span_s;
    int64_t end_ms;             /* where it ends: Unix ms, a whole step of the clock */
    uint16_t first;
    uint16_t n;
} owl_built_history;

/* what only the server knows for a screen, as it sent it last: on the heap, from the first it sends (NULL until
 * then), gone with new settings or a frame for the display */
typedef struct {
    bool has_values;
    int64_t values_ms;          /* when they came, Unix ms: out of its session, the age of what it heard last */
    owl_built_other others[OWL_SCREEN_TILES];   /* by the tile's place in the layout */
    bool has_histories;
    owl_built_history histories[OWL_SCREEN_TILES];
    owl_point *points;          /* every history's steps, each at its seconds from the start of its span */
    int point_n;
} owl_built_news;

/* the words the picture's tiles point at: they live as long as the picture */
typedef struct {
    char value[OWL_SCREEN_TILES][40];
    char note[OWL_SCREEN_TILES][16];
    char span[OWL_SCREEN_TILES][12];
    char foot[OWL_SCREEN_TILES][80];
} owl_built_words;

/* s's picture: values holds one entry a tile (read for the tiles of OWL_SOURCE_OWN), news what the server sent
 * for it (NULL: nothing yet); utc_ms: the time now in Unix ms, or OWL_NO_TIME before a server has said it;
 * online: in a session with the server, as the top of the screen says. The caller sets p's size, round and
 * mono; the tiles go into tiles, their words into words. The palette is the house's (OWL_THEME_ARCTIC) until
 * a display has one of its own */
void owl_built_picture(const owl_built_screen *s, const owl_built_value *values, const owl_built_news *news, int64_t utc_ms,
                       bool online, owl_built_words *words, owl_tile *tiles, owl_picture *p);

/* each tile's own value as the node it runs has it now; ages_s: each device's age by its place in the
 * wiring - seconds since its last reading, -1 none yet, 0 a device that reads nothing (an actuator) */
void owl_built_values(const owl_built_screen *s, const owl_node *n, const int32_t *ages_s, owl_built_value *out);

/* the CRC32 of what the picture shows - its name, its link, every tile's words and look, and the clock's
 * minute and zone: a screen is drawn again only when it changes */
uint32_t owl_built_signature(const owl_picture *p);

/* where a strip's pixels go: n of them, RGB565 in the chip's own order, whole rows from the top down */
typedef void (*owl_built_put)(void *ctx, const uint16_t *px, size_t n);

/* draws the picture in strips of whole rows: work holds room for pixels of 0x00RRGGBB and out as many 565
 * ones (at least one row of p->w); each strip goes to put */
void owl_built_draw(const owl_picture *p, uint32_t *work, uint16_t *out, int pixels, owl_built_put put, void *ctx);

/* -- a screen as it runs on a controller ------------------------------------------------------------- */

typedef struct {
    owl_built_screen screen;
    int place;                  /* its display's place in the wiring it runs; -1: none of its displays is it */
    bool itself;                /* it draws that display itself: no frame from the server came since */
    bool again;                 /* drawn at the next turn, whatever it shows */
    uint32_t signature;         /* what it showed when drawn last */
    owl_built_news *news;       /* what the server sent for it; NULL: nothing yet */
} owl_built_run;

/* The other controllers' values on the screen (docs/PROTOCOL.md 8.2), come at utc_ms: OWL_DONE_KEPT, or
 * OWL_DONE_UNUSABLE when they go with other settings than it runs or do not read - then it keeps what it had */
uint8_t owl_built_take_values(owl_built_run *run, const uint8_t *bytes, size_t n, int64_t utc_ms);

/* Its histories (8.3), as owl_built_take_values */
uint8_t owl_built_take_histories(owl_built_run *run, const uint8_t *bytes, size_t n);

/* What the server sent for the screen is gone: other settings came, or a frame (the server draws it) */
void owl_built_forget(owl_built_run *run);

/* the displays of the wiring the node runs, for each screen: a display whose id is the screen's draws
 * itself again, from the settings the screen holds; how many displays have a screen */
int owl_built_wire(owl_built_run *runs, int count, const owl_node *n);

/* the screen of a display, by its place in the wiring; NULL: it has none */
owl_built_run *owl_built_of(owl_built_run *runs, int count, int place);

/* the picture of a screen that draws itself, as everything stands: true when it is to be drawn now - it
 * differs from the one drawn last, or the screen was told to draw again; the picture's tiles and words are
 * frame's. The caller sets frame->picture's size, round and mono first; it draws the picture
 * (owl_built_draw), then keeps what it drew: run->signature = frame->signature, run->again = false */
typedef struct {
    owl_built_value values[OWL_SCREEN_TILES];
    owl_built_words words;
    owl_tile tiles[OWL_SCREEN_TILES];
    owl_picture picture;
    uint32_t signature;
} owl_built_frame;

bool owl_built_due(owl_built_run *run, const owl_node *n, const int32_t *ages_s, int64_t utc_ms, bool online,
                   owl_built_frame *frame);
