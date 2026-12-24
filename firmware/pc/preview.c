// owlpreview: what a controller draws on its own screen, drawn on this PC into PNG files
// (pc\build\shots), each picture three ways - in strips of 16 rows as a board sends them, in strips of
// 5, and whole - and the three compared pixel for pixel. A strip only reads what the frame worked
// out, so the three must be the same: a difference is a primitive that does not clip to its strip.
//   owlpreview          every picture, the check
// The renderer's check (check-*) draws every primitive and face once. The screens (home-*, clock-*,
// gauge-*, grid-*, offline-*, mono-*) are owl_screen's tiles with made-up values like the panel's demo:
// the same dashboard the server draws for the demo's Hall panel, in the look of OWLOS Air Quality UI.
// built-* is a screen built into the firmware (owl_built), the demo's Bedroom air, as the Air Quality
// board draws it with no server yet: its own values from its node, the history and the time still to come;
// built-news-* one with what only the server knows - another controller's values, the histories in whole
// steps (docs/PROTOCOL.md 8.2, 8.3) - from their bytes, as a board takes them.
// Exit code: 0 the same everywhere, 1 a difference or a file not written.
#include <math.h>
#include <stdbool.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "font.h"
#include "gfx.h"
#include "owl_built.h"
#include "owl_screen.h"
#include "owl_wire.h"
#include "png.h"

#define DEGREE "\xC2\xB0"
#define DOT "\xC2\xB7"

typedef struct {
    const char *name;
    int w;
    int h;
    void (*draw)(canvas_t *cv, int w, int h);
} scene;

// -- the renderer's check: every primitive and every face once, laid out from the screen's own size -----

// a line of words in f at y, moved down a line; left out when it does not fit the room
static void face_line(canvas_t *cv, const font_t *f, int x, int *y, int width, int bottom, const char *words, uint32_t c)
{
    if (*y + FONT_LINE_H(f) > bottom || font_width(f, words) > width) {
        return;
    }
    font_text(cv, f, x, *y, words, c, 256);
    *y += FONT_LINE_H(f);
}

static void draw_check(canvas_t *cv, int w, int h)
{
    const uint32_t ground = RGB(3, 8, 18), quiet = RGB(46, 130, 178), prim = RGB(92, 225, 255);
    const uint32_t focus = RGB(234, 247, 255), dim = RGB(120, 160, 196);
    const uint32_t good = RGB(70, 235, 170), wait = RGB(255, 214, 70), alarm = RGB(255, 72, 88);
    gfx_fill(cv, 0, 0, w, h, ground, 256);
    const int pad = w / 40 > 2 ? w / 40 : 2;

    // the left half: Cascadia's faces, the biggest first, as many as there is room for, then MICRO
    const int half = w / 2 - pad;
    int y = pad;
    face_line(cv, &FONT_TEMP, pad, &y, half, h - pad, "21" DEGREE, focus);
    face_line(cv, &FONT_HUGE, pad, &y, half, h - pad, "-3.5" DEGREE, focus);
    face_line(cv, &FONT_HUD, pad, &y, half, h - pad, "08:42 50%", focus);
    face_line(cv, &FONT_BIG, pad, &y, half, h - pad, "+12.5" DEGREE "C", focus);
    face_line(cv, &FONT_VAL, pad, &y, half, h - pad, "1013 hPa", dim);
    face_line(cv, &FONT_LABEL, pad, &y, half, h - pad, "K\xC3\xBC" "che " DOT " Wohnzimmer", dim);
    face_line(cv, &FONT_MEDIUM, pad, &y, half, h - pad, "Gas (MQ135) 0.41 V", dim);
    face_line(cv, &FONT_SMALL, pad, &y, half, h - pad, "the smallest face 0123456789", dim);
    if (y + 12 <= h - pad) {
        micro_text(cv, pad, y + 2, "OWLOS 3X5", prim, 256, 2);
    }
    if (y + 20 <= h - pad) {
        micro_text(cv, pad, y + 14, "THE HUD FONT OF OWL FLY 21*C", quiet, 256, 1);
    }

    // the right half: the primitives, three by three
    const int gx = w / 2 + pad / 2;
    const int cw = (w - gx - pad) / 3;
    const int ch = (h - 2 * pad) / 3;
    const float r = (float)(cw < ch ? cw : ch) * 0.4f;
    for (int i = 0; i < 9; i++) {
        const float cx = (float)(gx + (i % 3) * cw) + (float)cw / 2.0f;
        const float cy = (float)(pad + (i / 3) * ch) + (float)ch / 2.0f;
        switch (i) {
        case 0:    // lines one, two and three pixels wide
            for (int k = 0; k < 3; k++) {
                const float lx = cx - r + (float)k * r * 0.6f;
                gfx_line(cv, lx, cy - r, lx + r * 0.5f, cy + r, (float)(k + 1), wait, 256);
            }
            break;
        case 1:    // a ring over a glow, a disc in it
            gfx_glow(cv, cx, cy, r, RGB(40, 80, 160), 160);
            gfx_ring(cv, cx, cy, r * 0.7f, 2.0f, focus, 256);
            gfx_disc(cv, cx, cy, r * 0.35f, alarm, 200);
            break;
        case 2: {  // a polygon and a triangle
            const float kite[8] = { cx - r * 0.6f, cy + r, cx, cy - r, cx + r * 0.6f, cy + r, cx, cy + r * 0.4f };
            gfx_poly(cv, kite, 4, good, 220);
            gfx_tri(cv, cx - r, cy - r, cx - r * 0.4f, cy - r, cx - r, cy - r * 0.4f, wait, 256);
            break;
        }
        case 3: {  // a sector as a comet, its tail faint, its glow added
            const sector_fx_t halo = { .fade = 0.9f, .add = 1 };
            const sector_fx_t core = { .fade = 0.7f };
            gfx_sector(cv, cx, cy, r * 0.62f, r * 1.0f, -135.0f, 60.0f, prim, 46, &halo);
            gfx_sector(cv, cx, cy, r * 0.72f, r * 0.9f, -135.0f, 60.0f, prim, 235, &core);
            break;
        }
        case 4: {  // a dashed ring
            const sector_fx_t dashes = { .dashes = 24, .duty = 0.5f };
            gfx_sector(cv, cx, cy, r * 0.8f, r, 0.0f, 360.0f, quiet, 230, &dashes);
            break;
        }
        case 5: {  // a ring with a glint
            const sector_fx_t glint = { .glint = 45.0f, .glint_w = 40.0f, .glint_gain = 2.0f };
            gfx_sector(cv, cx, cy, r * 0.85f, r, 0.0f, 360.0f, prim, 110, &glint);
            break;
        }
        case 6:    // a hatch
            gfx_hatch(cv, (int)(cx - r), (int)(cy - r * 0.3f), (int)(2.0f * r), (int)(r * 0.6f), quiet, 200);
            break;
        case 7:    // an arc as a polyline, a line's pieces edge to edge
            gfx_arc(cv, cx, cy, r, -120.0f, 120.0f, 2.0f, dim, 256);
            gfx_seg(cv, cx - r * 0.6f, cy + r * 0.5f, cx, cy, 2.0f, good, 160);
            gfx_seg(cv, cx, cy, cx + r * 0.6f, cy + r * 0.5f, 2.0f, good, 160);
            break;
        default:   // points between the pixels
            for (int k = 0; k < 5; k++) {
                gfx_dot(cv, cx - r + (float)k * r * 0.5f + 0.25f * (float)k, cy, focus, 256);
            }
            break;
        }
    }
}

// -- the screens: owl_screen with the demo's dashboard ------------------------------------------------

// days from 1 January 1970 to a date: Howard Hinnant's days_from_civil
static int64_t days_from_civil(int y, int m, int d)
{
    y -= m <= 2 ? 1 : 0;
    const int64_t era = (y >= 0 ? y : y - 399) / 400;
    const int64_t yoe = y - era * 400;
    const int64_t doy = (153 * (m + (m > 2 ? -3 : 9)) + 2) / 5 + d - 1;
    const int64_t doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
    return era * 146097 + doe - 719468;
}

// the time the server's picture of the demo was drawn at: Thursday 24 December, 10:37
static int64_t demo_now(void)
{
    return days_from_civil(2026, 12, 24) * 86400 + 10 * 3600 + 37 * 60;
}

#define DAY_STEPS 96      // a value's day: a step every quarter of an hour
#define GRAPH_STEPS 120   // a graph's: every 12 minutes

static owl_point s_room_day[DAY_STEPS];
static owl_point s_out_day[DAY_STEPS];
static owl_point s_room_graph[GRAPH_STEPS];
static owl_point s_light_day[DAY_STEPS];
static owl_point s_motion_day[DAY_STEPS];
static owl_point s_pump_day[DAY_STEPS];

// a day of a temperature, made up: a slow wave round mid with a little spread in each step
static void make_wave(owl_point *p, int n, int span, float mid, float swing, float spread, float phase)
{
    for (int i = 0; i < n; i++) {
        const float x = (float)i / (float)(n - 1);
        const float wobble = 0.08f * sinf(x * 97.0f) * swing;
        const float v = mid + swing * sinf(x * 6.2831853f * 1.25f + phase) + wobble;
        const float s = spread * (0.6f + 0.4f * fabsf(sinf(x * 41.0f)));
        p[i].at = (int32_t)((int64_t)span * i / (n - 1));
        p[i].avg = v;
        p[i].min = v - s;
        p[i].max = v + s;
    }
}

// a day of a bool, made up: on for the share given in each step, nothing elsewhere
static void make_bool(owl_point *p, int n, int span, const int *on_steps, const float *shares, int count)
{
    for (int i = 0; i < n; i++) {
        p[i].at = (int32_t)((int64_t)span * i / (n - 1));
        p[i].avg = 0.0f;
        p[i].min = 0.0f;
        p[i].max = 0.0f;
    }
    for (int k = 0; k < count; k++) {
        const int i = on_steps[k];
        if (i >= 0 && i < n) {
            p[i].avg = shares[k];
            p[i].max = shares[k];
        }
    }
}

static void make_series(void)
{
    static bool made = false;
    if (made) {
        return;
    }
    made = true;
    make_wave(s_room_day, DAY_STEPS, 86400, 21.3f, 1.1f, 0.05f, 0.4f);
    make_wave(s_out_day, DAY_STEPS, 86400, 3.5f, 4.0f, 0.15f, -1.2f);
    make_wave(s_room_graph, GRAPH_STEPS, 86400, 21.3f, 1.1f, 0.05f, 0.4f);
    static const int light_at[] = { 30, 31, 32, 33, 34, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79 };
    static const float light_share[] = { 0.4f, 1.0f, 1.0f, 1.0f, 0.6f, 0.3f, 1.0f, 1.0f, 1.0f, 1.0f,
                                         1.0f, 1.0f, 0.8f, 1.0f, 0.5f };
    make_bool(s_light_day, DAY_STEPS, 86400, light_at, light_share, 15);
    static const int motion_at[] = { 4, 9, 22, 31, 33, 40, 48, 52, 57, 63, 66, 74, 81, 88, 93 };
    static const float motion_share[] = { 0.3f, 0.2f, 0.4f, 0.6f, 0.2f, 0.3f, 0.5f, 0.2f, 0.4f, 0.3f,
                                          0.6f, 0.2f, 0.4f, 0.3f, 0.5f };
    make_bool(s_motion_day, DAY_STEPS, 86400, motion_at, motion_share, 15);
    static const int pump_at[] = { 90 };
    static const float pump_share[] = { 0.6f };
    make_bool(s_pump_day, DAY_STEPS, 86400, pump_at, pump_share, 1);
}

static owl_tile tile_of(owl_tile_kind kind, int x, int y, int w, int h, const char *label)
{
    owl_tile t;
    memset(&t, 0, sizeof t);
    t.kind = kind;
    t.x = (uint8_t)x;
    t.y = (uint8_t)y;
    t.w = (uint8_t)w;
    t.h = (uint8_t)h;
    t.label = label;
    t.value = "";
    t.unit = "";
    t.unit_code = "";
    t.foot = "";
    t.note = "";
    t.span = "";
    t.look = OWL_LOOK_LIVE;
    t.on = -1;
    return t;
}

// the demo's Home dashboard: four columns by three rows, as the server's picture of the Hall panel
static int home_tiles(owl_tile *tiles)
{
    make_series();
    int n = 0;
    tiles[n++] = tile_of(OWL_TILE_CLOCK, 0, 0, 1, 1, "");

    owl_tile room = tile_of(OWL_TILE_VALUE, 1, 0, 1, 1, "Living room");
    room.value = "21.6";
    room.unit = DEGREE "C";
    room.unit_code = "C";
    room.foot = "Day 20.1 to 22.5 " DEGREE "C";
    room.series = s_room_day;
    room.series_n = DAY_STEPS;
    room.span_s = 86400;
    tiles[n++] = room;

    owl_tile humidity = tile_of(OWL_TILE_GAUGE, 2, 0, 1, 1, "Living room humidity");
    humidity.value = "50";
    humidity.unit = "%";
    humidity.unit_code = "%";
    humidity.has_number = true;
    humidity.number = 50.0f;
    humidity.min = 20.0f;
    humidity.max = 80.0f;
    tiles[n++] = humidity;

    owl_tile outside = tile_of(OWL_TILE_VALUE, 3, 0, 1, 1, "Outside");
    outside.value = "5.1";
    outside.unit = DEGREE "C";
    outside.unit_code = "C";
    outside.foot = "Day -0.8 to 7.8 " DEGREE "C";
    outside.series = s_out_day;
    outside.series_n = DAY_STEPS;
    outside.span_s = 86400;
    tiles[n++] = outside;

    owl_tile graph = tile_of(OWL_TILE_GRAPH, 0, 1, 2, 2, "Living room, the day");
    graph.unit = DEGREE "C";
    graph.unit_code = "C";
    graph.span = "1 day";
    graph.series = s_room_graph;
    graph.series_n = GRAPH_STEPS;
    graph.span_s = 86400;
    tiles[n++] = graph;

    owl_tile light = tile_of(OWL_TILE_SWITCH, 2, 1, 1, 1, "Worktop light");
    light.value = "Off";
    light.on = 0;
    light.is_bool = true;
    light.foot = "On 23 % of the day";
    light.series = s_light_day;
    light.series_n = DAY_STEPS;
    light.span_s = 86400;
    tiles[n++] = light;

    owl_tile sofa = tile_of(OWL_TILE_VALUE, 3, 1, 1, 1, "Sofa");
    sofa.value = "No motion";
    sofa.is_bool = true;
    sofa.foot = "Motion 5 % of the day";
    sofa.series = s_motion_day;
    sofa.series_n = DAY_STEPS;
    sofa.span_s = 86400;
    tiles[n++] = sofa;

    tiles[n++] = tile_of(OWL_TILE_TEXT, 2, 2, 1, 1, "Greenhouse");

    owl_tile pump = tile_of(OWL_TILE_SWITCH, 3, 2, 1, 1, "Pump");
    pump.value = "Off";
    pump.on = 0;
    pump.is_bool = true;
    pump.foot = "On 1 % of the day";
    pump.series = s_pump_day;
    pump.series_n = DAY_STEPS;
    pump.span_s = 86400;
    tiles[n++] = pump;
    return n;
}

static void draw_picture(canvas_t *cv, const owl_picture *p)
{
    owl_plan plan;
    owl_screen_plan(p, &plan);
    owl_screen_strip(cv, p, &plan);
}

// the demo's Home as the Hall panel shows it: online, an hour east of UTC
static owl_picture home_picture(int w, int h, owl_tile *tiles, int n, owl_theme theme)
{
    const owl_picture p = {
        .w = w,
        .h = h,
        .columns = 4,
        .rows = 3,
        .tiles = tiles,
        .tile_n = n,
        .local_now = demo_now(),
        .name = "Home",
        .link = OWL_LINK_ONLINE,
        .theme = theme,
        .has_offset = true,
        .offset_s = 3600,
    };
    return p;
}

static void draw_home(canvas_t *cv, int w, int h)
{
    owl_tile tiles[OWL_SCREEN_TILES];
    const int n = home_tiles(tiles);
    const owl_picture p = home_picture(w, h, tiles, n, OWL_THEME_ARCTIC);
    draw_picture(cv, &p);
}

// the same at night: the warm palette with no blue, for a display that stays on in a bedroom
static void draw_home_night(canvas_t *cv, int w, int h)
{
    owl_tile tiles[OWL_SCREEN_TILES];
    const int n = home_tiles(tiles);
    const owl_picture p = home_picture(w, h, tiles, n, OWL_THEME_NIGHT);
    draw_picture(cv, &p);
}

// a round display: one tile alone on its face, or a grid of two by two in the square inside the glass
static owl_picture round_picture(int w, int h, owl_tile *tiles, int n, int columns, int rows)
{
    const owl_picture p = {
        .w = w,
        .h = h,
        .round = true,
        .columns = columns,
        .rows = rows,
        .tiles = tiles,
        .tile_n = n,
        .local_now = demo_now(),
        .name = "Home",
        .link = OWL_LINK_ONLINE,
        .has_offset = true,
        .offset_s = 3600,
    };
    return p;
}

static void draw_round_clock(canvas_t *cv, int w, int h)
{
    owl_tile clock = tile_of(OWL_TILE_CLOCK, 0, 0, 1, 1, "");
    const owl_picture p = round_picture(w, h, &clock, 1, 1, 1);
    draw_picture(cv, &p);
}

static void draw_round_gauge(canvas_t *cv, int w, int h)
{
    owl_tile tiles[OWL_SCREEN_TILES];
    home_tiles(tiles);
    owl_tile humidity = tiles[2];
    humidity.x = 0;
    humidity.y = 0;
    const owl_picture p = round_picture(w, h, &humidity, 1, 1, 1);
    draw_picture(cv, &p);
}

static void draw_round_grid(canvas_t *cv, int w, int h)
{
    owl_tile home[OWL_SCREEN_TILES];
    home_tiles(home);
    owl_tile tiles[4] = { home[0], home[1], home[2], home[3] };
    for (int i = 0; i < 4; i++) {
        tiles[i].x = (uint8_t)(i % 2);
        tiles[i].y = (uint8_t)(i / 2);
    }
    const owl_picture p = round_picture(w, h, tiles, 4, 2, 2);
    draw_picture(cv, &p);
}

// the server gone: the controller still draws - its own values, the clock on its own time - and every value
// the server sent it is stale, dimmed, its age beside its name; the band at the top says OFFLINE
static void draw_offline(canvas_t *cv, int w, int h)
{
    owl_tile tiles[OWL_SCREEN_TILES];
    const int n = home_tiles(tiles);
    for (int i = 0; i < n; i++) {
        if (tiles[i].kind != OWL_TILE_TEXT && tiles[i].kind != OWL_TILE_CLOCK) {
            tiles[i].look = OWL_LOOK_STALE;
            tiles[i].note = "12 min ago";
        }
    }
    owl_picture p = home_picture(w, h, tiles, n, OWL_THEME_ARCTIC);
    p.link = OWL_LINK_OFFLINE;
    draw_picture(cv, &p);
}

// a display of one colour (the SSD1306): the clock beside the room's temperature, or the temperature alone
static void draw_mono(canvas_t *cv, int w, int h)
{
    owl_tile home[OWL_SCREEN_TILES];
    home_tiles(home);
    owl_tile tiles[2] = { home[0], home[1] };
    tiles[1].x = 1;
    const bool both = h >= 64;
    const owl_picture p = {
        .w = w,
        .h = h,
        .mono = true,
        .columns = both ? 2 : 1,
        .rows = 1,
        .tiles = both ? tiles : &tiles[1],
        .tile_n = both ? 2 : 1,
        .local_now = demo_now(),
        .link = OWL_LINK_ONLINE,
        .has_offset = true,
        .offset_s = 3600,
    };
    if (!both) {
        tiles[1].x = 0;
    }
    draw_picture(cv, &p);
}

// -- a screen built into the firmware: the demo's Bedroom air, from its layout's and settings' bytes ------

static void tile_bytes(owl_w *w, uint8_t kind, uint8_t x, uint8_t y, uint8_t tw, uint8_t th)
{
    owl_w_u8(w, kind);
    owl_w_u8(w, x);
    owl_w_u8(w, y);
    owl_w_u8(w, tw);
    owl_w_u8(w, th);
}

static void setting_bytes(owl_w *w, const char *title, const char *device, const char *name, float min, float max, uint16_t hours)
{
    owl_w_str8(w, title);
    owl_w_u8(w, device[0] ? OWL_SOURCE_OWN : OWL_SOURCE_NONE);
    owl_w_str8(w, device);
    owl_w_str8(w, name);
    owl_w_f32(w, min);
    owl_w_f32(w, max);
    owl_w_u16(w, hours);
}

static void draw_built(canvas_t *cv, int w, int h)
{
    static uint8_t layout[128];
    static uint8_t settings[1024];
    owl_w l;
    owl_w_init(&l, layout, sizeof layout);
    owl_w_u8(&l, 1);
    owl_w_str8(&l, "screen");
    owl_w_u8(&l, 4);
    owl_w_u8(&l, 3);
    owl_w_u8(&l, 9);
    tile_bytes(&l, OWL_TILE_CLOCK, 0, 0, 1, 1);
    tile_bytes(&l, OWL_TILE_VALUE, 1, 0, 1, 1);
    tile_bytes(&l, OWL_TILE_VALUE, 2, 0, 1, 1);
    tile_bytes(&l, OWL_TILE_VALUE, 3, 0, 1, 1);
    tile_bytes(&l, OWL_TILE_GRAPH, 0, 1, 2, 2);
    tile_bytes(&l, OWL_TILE_GAUGE, 2, 1, 1, 1);
    tile_bytes(&l, OWL_TILE_VALUE, 3, 1, 1, 1);
    tile_bytes(&l, OWL_TILE_VALUE, 2, 2, 1, 1);
    tile_bytes(&l, OWL_TILE_VALUE, 3, 2, 1, 1);
    static owl_built_screen s;
    size_t used = 0;
    if (l.bad || !owl_built_layout(&s, layout, l.len, &used)) {
        return;
    }
    owl_w t;
    owl_w_init(&t, settings, sizeof settings);
    owl_w_u8(&t, 1);
    owl_w_u32(&t, s.key);
    owl_w_i32(&t, 3600);
    owl_w_u64(&t, 0);
    owl_w_i32(&t, 3600);
    owl_w_str8(&t, "Bedroom air");
    owl_w_u8(&t, 9);
    setting_bytes(&t, "", "", "", 0, 0, 0);
    setting_bytes(&t, "eCO2", "air", "eco2", 0, 0, 0);
    setting_bytes(&t, "TVOC", "air", "tvoc", 0, 0, 0);
    setting_bytes(&t, "Bedroom", "climate", "temperature", 0, 0, 0);
    setting_bytes(&t, "eCO2, the night", "air", "eco2", 0, 0, 12);
    setting_bytes(&t, "Humidity", "climate", "humidity", 20, 80, 0);
    setting_bytes(&t, "Gas (MQ135)", "gas", "volts", 0, 0, 0);
    setting_bytes(&t, "CO (MQ7)", "co", "volts", 0, 0, 0);
    setting_bytes(&t, "Light", "light", "volts", 0, 0, 0);
    if (t.bad || owl_built_settings(&s, settings, t.len) != OWL_DONE_KEPT) {
        return;
    }

    // the board's node, as its wiring makes it, with readings that came: the gas sensor's just started
    static owl_node node;
    memset(&node, 0, sizeof node);
    const char *devices[][2] = { { "air", "ccs811" }, { "climate", "dht" }, { "gas", "ads1x15" }, { "co", "ads1x15" },
                                 { "light", "ads1x15" }, { "screen", "ili9486" } };
    node.wiring.count = 6;
    for (int i = 0; i < 6; i++) {
        strcpy(node.wiring.devices[i].id, devices[i][0]);
        strcpy(node.wiring.devices[i].driver, devices[i][1]);
    }
    owl_node_build(&node);
    owl_values_set_int(&node.values, owl_node_value(&node, 0, "eco2"), 612);
    owl_values_set_int(&node.values, owl_node_value(&node, 0, "tvoc"), 31);
    owl_values_set_text(&node.values, node.state[0], "warming_up");
    owl_values_set_float(&node.values, owl_node_value(&node, 1, "temperature"), 21.3f);
    owl_values_set_float(&node.values, owl_node_value(&node, 1, "humidity"), 47.0f);
    owl_values_set_text(&node.values, node.state[1], "ok");
    owl_values_set_float(&node.values, owl_node_value(&node, 3, "volts"), 0.41f);
    owl_values_set_text(&node.values, node.state[3], "ok");
    owl_values_set_float(&node.values, owl_node_value(&node, 4, "volts"), 2.27f);
    owl_values_set_text(&node.values, node.state[4], "ok");
    const int32_t ages[OWL_MAX_DEVICES] = { 4, 2, -1, 3, 3, 0 };
    static owl_built_run run;
    run.screen = s;
    owl_built_wire(&run, 1, &node);
    static owl_built_frame frame;
    frame.picture.w = w;
    frame.picture.h = h;
    owl_built_due(&run, &node, ages, OWL_NO_TIME, false, &frame);
    draw_picture(cv, &frame.picture);
}

// -- a screen built in, with what only the server knows: another controller's values and the histories --

static void other_setting_bytes(owl_w *w, const char *title, uint16_t hours)
{
    owl_w_str8(w, title);
    owl_w_u8(w, OWL_SOURCE_OTHER);
    owl_w_str8(w, "");
    owl_w_str8(w, "");
    owl_w_f32(w, 0.0f);
    owl_w_f32(w, 0.0f);
    owl_w_u16(w, hours);
}

/* a history's bytes (docs/PROTOCOL.md 8.3): a number's steps as a slow wave from lo to hi, or a bool's shares,
 * the steps from gap to gap + 5 missing (nothing read then) */
static void history_bytes(owl_w *w, uint8_t tile, bool is_bool, uint32_t span, int steps, uint64_t end, float lo, float hi, int gap)
{
    owl_w_u8(w, tile);
    owl_w_u8(w, is_bool ? 1 : 0);
    owl_w_u32(w, span);
    owl_w_u8(w, (uint8_t)steps);
    owl_w_u64(w, end);
    owl_w_u8(w, (uint8_t)(steps - 6));
    for (int i = 0; i < steps; i++) {
        if (i >= gap && i < gap + 6) {
            continue;
        }
        const float x = (float)i / (float)steps;
        const float v = lo + (hi - lo) * (0.5f + 0.5f * sinf(x * 6.2831853f * 1.25f + 0.8f));
        owl_w_u8(w, (uint8_t)i);
        if (is_bool) {
            const float on = i % 9 < 3 ? 0.35f + 0.2f * (float)(i % 3) : 0.0f;
            owl_w_f32(w, on);
            owl_w_f32(w, 0.0f);
            owl_w_f32(w, on > 0.0f ? 1.0f : 0.0f);
        } else {
            owl_w_f32(w, v);
            owl_w_f32(w, v - 0.15f * (hi - lo));
            owl_w_f32(w, v + 0.15f * (hi - lo));
        }
    }
}

static void draw_built_news(canvas_t *cv, int w, int h)
{
    static uint8_t layout[64];
    static uint8_t settings[512];
    owl_w l;
    owl_w_init(&l, layout, sizeof layout);
    owl_w_u8(&l, 1);
    owl_w_str8(&l, "screen");
    owl_w_u8(&l, 3);
    owl_w_u8(&l, 2);
    owl_w_u8(&l, 5);
    tile_bytes(&l, OWL_TILE_CLOCK, 0, 0, 1, 1);
    tile_bytes(&l, OWL_TILE_VALUE, 1, 0, 1, 1);
    tile_bytes(&l, OWL_TILE_VALUE, 2, 0, 1, 1);
    tile_bytes(&l, OWL_TILE_GRAPH, 0, 1, 2, 1);
    tile_bytes(&l, OWL_TILE_SWITCH, 2, 1, 1, 1);
    static owl_built_run run;
    size_t used = 0;
    if (l.bad || !owl_built_layout(&run.screen, layout, l.len, &used)) {
        return;
    }
    owl_w t;
    owl_w_init(&t, settings, sizeof settings);
    owl_w_u8(&t, 1);
    owl_w_u32(&t, run.screen.key);
    owl_w_i32(&t, 3600);
    owl_w_u64(&t, 0);
    owl_w_i32(&t, 3600);
    owl_w_str8(&t, "Bedroom");
    owl_w_u8(&t, 5);
    setting_bytes(&t, "", "", "", 0, 0, 0);
    setting_bytes(&t, "Bedroom", "climate", "temperature", 0, 0, 0);
    other_setting_bytes(&t, "Garden", 0);
    setting_bytes(&t, "Bedroom, 6 h", "climate", "temperature", 0, 0, 6);
    other_setting_bytes(&t, "Hall lamp", 0);
    if (t.bad || owl_built_settings(&run.screen, settings, t.len) != OWL_DONE_KEPT) {
        return;
    }

    static owl_node node;
    memset(&node, 0, sizeof node);
    node.wiring.count = 2;
    strcpy(node.wiring.devices[0].id, "climate");
    strcpy(node.wiring.devices[0].driver, "dht");
    strcpy(node.wiring.devices[1].id, "screen");
    strcpy(node.wiring.devices[1].driver, "ili9486");
    owl_node_build(&node);
    owl_values_set_float(&node.values, owl_node_value(&node, 0, "temperature"), 21.4f);
    owl_values_set_text(&node.values, node.state[0], "ok");
    const int32_t ages[OWL_MAX_DEVICES] = { 2, 0 };
    owl_built_wire(&run, 1, &node);

    // a Sunday at 19:37 on the display's clock; the garden's controller silent for an hour and five minutes
    const int64_t utc = 1900003020000LL;
    static uint8_t values[256];
    owl_w v;
    owl_w_init(&v, values, sizeof values);
    owl_w_u8(&v, 1);
    owl_w_u32(&v, run.screen.settings_crc);
    owl_w_u8(&v, 2);
    owl_w_u8(&v, 2);
    owl_w_u8(&v, OWL_OTHER_OFFLINE);
    owl_w_u8(&v, OWL_FLOAT);
    owl_w_str8(&v, "temperature");
    owl_w_str8(&v, "C");
    owl_w_f32(&v, 3.5f);
    owl_w_u64(&v, (uint64_t)(utc - 3900000));
    owl_w_u8(&v, 4);
    owl_w_u8(&v, OWL_OTHER_LIVE);
    owl_w_u8(&v, OWL_BOOL);
    owl_w_str8(&v, "on");
    owl_w_str8(&v, "");
    owl_w_u8(&v, 1);
    owl_w_u64(&v, 0);
    static uint8_t histories[8192];
    owl_w r;
    owl_w_init(&r, histories, sizeof histories);
    owl_w_u8(&r, 1);
    owl_w_u32(&r, run.screen.settings_crc);
    owl_w_u8(&r, 4);
    const uint64_t day_end = (uint64_t)(utc / 900000 * 900000);
    const uint64_t graph_end = (uint64_t)(utc / 180000 * 180000);
    history_bytes(&r, 1, false, 86400, 96, day_end, 19.6f, 22.8f, 40);
    history_bytes(&r, 2, false, 86400, 96, day_end, 1.2f, 7.9f, 70);
    history_bytes(&r, 3, false, 21600, 120, graph_end, 20.4f, 22.1f, 30);
    history_bytes(&r, 4, true, 86400, 96, day_end, 0.0f, 1.0f, 50);
    if (v.bad || r.bad || owl_built_take_values(&run, values, v.len, utc - 20000) != OWL_DONE_KEPT ||
        owl_built_take_histories(&run, histories, r.len) != OWL_DONE_KEPT) {
        return;
    }
    static owl_built_frame frame;
    frame.picture.w = w;
    frame.picture.h = h;
    owl_built_due(&run, &node, ages, utc, true, &frame);
    draw_picture(cv, &frame.picture);
}

static const scene SCENES[] = {
    { "check-480x320", 480, 320, draw_check },    // the ILI9486 and the ST7796 (3.5")
    { "check-320x240", 320, 240, draw_check },    // the ILI9341 and the ST7789 (2.8")
    { "check-240x240", 240, 240, draw_check },    // the GC9A01 (round 1.28") and the square ST7789
    { "home-480x320", 480, 320, draw_home },
    { "home-320x240", 320, 240, draw_home },
    { "home-night-480x320", 480, 320, draw_home_night },
    { "offline-480x320", 480, 320, draw_offline },
    { "clock-240x240-round", 240, 240, draw_round_clock },
    { "gauge-240x240-round", 240, 240, draw_round_gauge },
    { "grid-240x240-round", 240, 240, draw_round_grid },
    { "mono-128x64", 128, 64, draw_mono },
    { "mono-128x32", 128, 32, draw_mono },
    { "built-480x320", 480, 320, draw_built },
    { "built-news-480x320", 480, 320, draw_built_news },
    { "built-news-320x240", 320, 240, draw_built_news },
};

// -- drawing and comparing --------------------------------------------------------------------------

// the whole picture drawn in strips of rows (rows = h: in one go) into out, w * h pixels
static int draw_in_strips(const scene *s, int rows, uint32_t *out)
{
    const int w = s->w, h = s->h;
    uint32_t *strip = malloc((size_t)w * (size_t)rows * sizeof(uint32_t));
    if (strip == NULL) {
        return 0;
    }
    for (int y0 = 0; y0 < h; y0 += rows) {
        int n = h - y0 < rows ? h - y0 : rows;
        memset(strip, 0x5A, (size_t)w * (size_t)rows * sizeof(uint32_t));   // what was there before: any bytes
        canvas_t cv = { strip, y0, n, w };
        s->draw(&cv, w, h);
        memcpy(out + (size_t)y0 * (size_t)w, strip, (size_t)w * (size_t)n * sizeof(uint32_t));
    }
    free(strip);
    return 1;
}

static int write_png(const char *path, const uint32_t *px, int w, int h)
{
    uint8_t *rgba = malloc((size_t)w * (size_t)h * 4);
    if (rgba == NULL) {
        return 0;
    }
    for (size_t i = 0; i < (size_t)w * (size_t)h; i++) {
        rgba[i * 4 + 0] = (uint8_t)(px[i] >> 16);
        rgba[i * 4 + 1] = (uint8_t)(px[i] >> 8);
        rgba[i * 4 + 2] = (uint8_t)px[i];
        rgba[i * 4 + 3] = 255;
    }
    int ok = png_write(path, rgba, w, h);
    free(rgba);
    return ok;
}

// the first pixel where a and b differ, or -1
static long first_difference(const uint32_t *a, const uint32_t *b, int w, int h)
{
    for (long i = 0; i < (long)w * (long)h; i++) {
        if (a[i] != b[i]) {
            return i;
        }
    }
    return -1;
}

int main(void)
{
    int failed = 0;
    for (size_t k = 0; k < sizeof SCENES / sizeof SCENES[0]; k++) {
        const scene *s = &SCENES[k];
        const int w = s->w, h = s->h;
        uint32_t *whole = malloc((size_t)w * (size_t)h * sizeof(uint32_t));
        uint32_t *by16 = malloc((size_t)w * (size_t)h * sizeof(uint32_t));
        uint32_t *by5 = malloc((size_t)w * (size_t)h * sizeof(uint32_t));
        if (whole == NULL || by16 == NULL || by5 == NULL
            || !draw_in_strips(s, h, whole) || !draw_in_strips(s, 16, by16) || !draw_in_strips(s, 5, by5)) {
            printf("%s: no memory\n", s->name);
            return 1;
        }
        long d16 = first_difference(whole, by16, w, h), d5 = first_difference(whole, by5, w, h);
        if (d16 < 0 && d5 < 0) {
            printf("%-22s strips SAME\n", s->name);
        } else {
            long at = d16 >= 0 ? d16 : d5;
            printf("%-22s strips DIFFER, first at x %ld y %ld\n", s->name, at % w, at / w);
            failed = 1;
        }
        char path[128];
        snprintf(path, sizeof path, "build\\shots\\%s.png", s->name);
        if (!write_png(path, whole, w, h)) {
            printf("could not write %s\n", path);
            failed = 1;
        }
        free(whole);
        free(by16);
        free(by5);
    }
    return failed;
}
