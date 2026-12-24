/* owlscreen: the server's screens drawn with the controllers' own C (docs/ARCHITECTURE.md 11.2): owl_gfx and
 * owl_screen as the firmware builds them, so a display shows the same picture whether its controller draws it
 * or the server does. The server's NativeScreenPainter (Owlos.Render) writes a picture's bytes, this reads
 * them into owl_screen's picture and draws it whole; the painter brings it down to the frame's palette.
 *
 * The picture's bytes (Owlos.Render/PictureBytes.cs writes them), little-endian, str8 a length byte and that
 * many bytes of UTF-8:
 *   u8 version (1), u16 width, u16 height, u8 flags (1 round, 2 one colour, 4 the zone known), u8 theme,
 *   u8 columns, u8 rows, i64 the display's clock (seconds since 1970; INT64_MIN none), i32 its offset from UTC
 *   (seconds east), u8 link (0 none, 1 online, 2 offline), str8 the dashboard's name, u8 tiles, and each tile:
 *     u8 kind, u8 x, u8 y, u8 w, u8 h, u8 look, i8 on (-1 not a bool), u8 flags (1 a number, 2 a bool's
 *     history), f32 number, f32 min, f32 max, str8 label, value, unit, unit code, foot, note, span,
 *     i32 the history's span in seconds, u16 its steps, and each step: i32 at, f32 avg, f32 min, f32 max.
 *
 * One drawing at a time: the drawing keeps its working rows in static memory, as on a controller. */
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <string.h>

#include "owl_screen.h"

#ifdef _WIN32
#define OWL_EXPORT __declspec(dllexport)
#else
#define OWL_EXPORT __attribute__((visibility("default")))
#endif

#define PICTURE_VERSION 1

/* the most a picture holds: every string at its longest, every history at its longest */
#define STRINGS (1 + OWL_SCREEN_TILES * 7)
static char s_text[STRINGS * 256];
static owl_point s_points[OWL_SCREEN_TILES * OWL_SERIES_MAX];
static owl_tile s_tiles[OWL_SCREEN_TILES];

typedef struct {
    const uint8_t *p;
    size_t n;
    size_t at;
    bool bad;
    size_t text;            /* the bytes of s_text used */
} reader;

static const uint8_t *take(reader *r, size_t n)
{
    if (r->bad || r->n - r->at < n) {
        r->bad = true;
        return NULL;
    }
    const uint8_t *at = r->p + r->at;
    r->at += n;
    return at;
}

static uint8_t u8(reader *r)
{
    const uint8_t *p = take(r, 1);
    return p != NULL ? p[0] : 0;
}

static uint16_t u16(reader *r)
{
    const uint8_t *p = take(r, 2);
    return p != NULL ? (uint16_t)(p[0] | p[1] << 8) : 0;
}

static uint32_t u32(reader *r)
{
    const uint8_t *p = take(r, 4);
    return p != NULL ? (uint32_t)p[0] | (uint32_t)p[1] << 8 | (uint32_t)p[2] << 16 | (uint32_t)p[3] << 24 : 0;
}

static int64_t i64(reader *r)
{
    const uint64_t lo = u32(r);
    const uint64_t hi = u32(r);
    return (int64_t)(lo | hi << 32);
}

static float f32(reader *r)
{
    const uint32_t bits = u32(r);
    float f;
    memcpy(&f, &bits, sizeof f);
    return f;
}

/* a str8, kept in s_text with its ending zero: "" when the bytes run out */
static const char *str8(reader *r)
{
    const size_t n = u8(r);
    const uint8_t *p = take(r, n);
    if (p == NULL || r->text + n + 1 > sizeof s_text || memchr(p, 0, n) != NULL) {
        r->bad = true;
        return "";
    }
    char *s = s_text + r->text;
    memcpy(s, p, n);
    s[n] = '\0';
    r->text += n + 1;
    return s;
}

/* the picture of the bytes, its tiles in s_tiles and its words in s_text: false when they do not read */
static bool read_picture(const uint8_t *bytes, size_t n, owl_picture *p)
{
    reader r = { bytes, n, 0, false, 0 };
    memset(p, 0, sizeof *p);
    if (u8(&r) != PICTURE_VERSION) {
        return false;
    }
    p->w = u16(&r);
    p->h = u16(&r);
    const uint8_t flags = u8(&r);
    p->round = (flags & 1) != 0;
    p->mono = (flags & 2) != 0;
    p->has_offset = (flags & 4) != 0;
    const uint8_t theme = u8(&r);
    p->theme = theme == OWL_THEME_NIGHT ? OWL_THEME_NIGHT : OWL_THEME_ARCTIC;
    p->columns = u8(&r);
    p->rows = u8(&r);
    p->local_now = i64(&r);
    p->offset_s = (int32_t)u32(&r);
    const uint8_t link = u8(&r);
    p->link = link <= OWL_LINK_OFFLINE ? (owl_link_state)link : OWL_LINK_NONE;
    p->name = str8(&r);
    const int count = u8(&r);
    if (r.bad || p->w < 1 || p->h < 1 || count > OWL_SCREEN_TILES) {
        return false;
    }
    int used = 0;
    for (int i = 0; i < count; i++) {
        owl_tile *t = &s_tiles[i];
        memset(t, 0, sizeof *t);
        const uint8_t kind = u8(&r);
        t->kind = kind <= OWL_TILE_CLOCK ? (owl_tile_kind)kind : OWL_TILE_TEXT;
        t->x = u8(&r);
        t->y = u8(&r);
        t->w = u8(&r);
        t->h = u8(&r);
        const uint8_t look = u8(&r);
        t->look = look <= OWL_LOOK_PENDING ? (owl_tile_look)look : OWL_LOOK_MISSING;
        t->on = (int8_t)u8(&r);
        const uint8_t tile_flags = u8(&r);
        t->has_number = (tile_flags & 1) != 0;
        t->is_bool = (tile_flags & 2) != 0;
        t->number = f32(&r);
        t->min = f32(&r);
        t->max = f32(&r);
        t->label = str8(&r);
        t->value = str8(&r);
        t->unit = str8(&r);
        t->unit_code = str8(&r);
        t->foot = str8(&r);
        t->note = str8(&r);
        t->span = str8(&r);
        t->span_s = (int32_t)u32(&r);
        const int steps = u16(&r);
        if (r.bad || steps > OWL_SERIES_MAX) {
            return false;
        }
        owl_point *points = s_points + used;
        for (int k = 0; k < steps; k++) {
            points[k].at = (int32_t)u32(&r);
            points[k].avg = f32(&r);
            points[k].min = f32(&r);
            points[k].max = f32(&r);
        }
        t->series = points;
        t->series_n = (uint16_t)steps;
        used += steps;
    }
    if (r.bad || r.at != r.n) {
        return false;
    }
    p->tiles = s_tiles;
    p->tile_n = count;
    return true;
}

/* the version of the picture's bytes this library reads */
OWL_EXPORT int owlscreen_version(void)
{
    return PICTURE_VERSION;
}

/* draws the picture of the bytes into px, its width times its height pixels of 0x00RRGGBB row by row: 0 drawn,
 * -1 the bytes are not a picture, -2 px has room for fewer pixels than the picture's */
OWL_EXPORT int owlscreen_draw(const uint8_t *bytes, int n, uint32_t *px, int pixels)
{
    owl_picture p;
    if (bytes == NULL || n < 1 || !read_picture(bytes, (size_t)n, &p)) {
        return -1;
    }
    if (px == NULL || pixels < p.w * p.h) {
        return -2;
    }
    owl_plan plan;
    owl_screen_plan(&p, &plan);
    canvas_t cv = { px, 0, p.h, p.w };
    owl_screen_strip(&cv, &p, &plan);
    return 0;
}
