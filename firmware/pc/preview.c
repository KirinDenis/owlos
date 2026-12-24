// owlpreview: what a controller draws on its own screen, drawn on this PC into PNG files
// (pc\build\shots), each picture three ways - in strips of 16 rows as a board sends them, in strips of
// 5, and whole - and the three compared pixel for pixel. A strip only reads what the frame worked
// out, so the three must be the same: a difference is a primitive that does not clip to its strip.
//   owlpreview          every picture, the check
// The renderer's check (check-*) draws every primitive and font once. The screens (home-*, clock-*,
// gauge-*) are owl_screen's tiles with made-up values like the panel's demo: the same dashboard the
// server draws for the demo's Hall panel, to set beside the server's picture.
// Exit code: 0 the same everywhere, 1 a difference or a file not written.
#include <math.h>
#include <stdbool.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "font.h"
#include "gfx.h"
#include "owl_screen.h"
#include "png.h"

#define MINUS "\xE2\x88\x92"   // U+2212, the minus sign: as wide as a figure, where '-' is not
#define DEGREE "\xC2\xB0"
#define DOT "\xC2\xB7"

typedef struct {
    const char *name;
    int w;
    int h;
    void (*draw)(canvas_t *cv, int w, int h);
} scene;

// -- the renderer's check: every primitive and every font once, laid out from the screen's own size -----

static void draw_check(canvas_t *cv, int w, int h)
{
    const uint32_t ground = RGB(13, 17, 23), quiet = RGB(88, 98, 112), text = RGB(226, 232, 240);
    const uint32_t green = RGB(52, 199, 89), amber = RGB(255, 179, 64), red = RGB(255, 69, 58);
    gfx_fill(cv, 0, 0, w, h, ground, 256);

    // a tile's surface, see-through over the ground, and a line of the grid under it
    const int pad = w / 40;
    const int tw = (w - 3 * pad) / 2;
    const int th = (h - 3 * pad) / 2;
    gfx_hline(cv, 0, w - 1, pad + th + pad / 2, quiet, 96);
    gfx_fill(cv, pad, pad, tw, th, RGB(30, 38, 48), 256);
    gfx_fill(cv, 2 * pad + tw, pad, tw, th, RGB(30, 38, 48), 200);

    // the first tile: a name, a value, its unit, its age
    font_text(cv, &FONT_BOOK_12, pad * 2, pad * 2, "Kuchy\xC5\x88" "a " DOT " teplota", quiet, 256);
    const font_t *big = w >= 480 ? &FONT_BOLD_58 : &FONT_BOLD_38;
    int x = font_text(cv, big, pad * 2, pad * 2 + FONT_LINE_H(&FONT_BOOK_12), "21.5", text, 256);
    font_text(cv, &FONT_BOOK_17, pad * 2 + x + 2, pad * 2 + FONT_LINE_H(&FONT_BOOK_12), DEGREE "C", quiet, 256);
    font_text(cv, &FONT_BOOK_12, pad * 2, pad + th - FONT_LINE_H(&FONT_BOOK_12) - pad / 2, "12 s ago", quiet, 256);

    // the second tile: a gauge's arc, its needle and its ends
    const float cx = (float)(2 * pad + tw + tw / 2), cy = (float)pad + (float)th * 0.618f;
    const float r = (float)(th < tw ? th : tw) * 0.42f;
    gfx_arc(cv, cx, cy, r, -120.0f, 120.0f, 3.0f, quiet, 160);
    gfx_arc(cv, cx, cy, r, -120.0f, 30.0f, 5.0f, green, 256);
    gfx_line(cv, cx, cy, cx + r * 0.80f, cy - r * 0.46f, 2.0f, text, 256);
    gfx_disc(cv, cx, cy, 4.0f, text, 256);
    micro_text(cv, (int)(cx - r), (int)(cy + r * 0.55f), "0", quiet, 256, 1);
    micro_text(cv, (int)(cx + r) - 7, (int)(cy + r * 0.55f), "40", quiet, 256, 1);

    // the lower half: lines of one, two and three pixels, a ring, a disc, a glow, a polygon, the fonts
    const int y2 = 2 * pad + th;
    for (int i = 0; i < 3; i++) {
        float lx = (float)(pad + i * 10);
        gfx_line(cv, lx, (float)(y2 + 4), lx + 30.0f, (float)(y2 + th - 4), (float)(i + 1), amber, 256);
    }
    gfx_ring(cv, (float)(pad + 70), (float)(y2 + th / 2), (float)(th / 4), 2.0f, text, 256);
    gfx_disc(cv, (float)(pad + 70), (float)(y2 + th / 2), (float)(th / 8), red, 200);
    gfx_glow(cv, (float)(pad + 70), (float)(y2 + th / 2), (float)(th / 3), RGB(40, 80, 160), 160);
    const float kite[8] = {
        (float)(pad + 110), (float)(y2 + th - 6), (float)(pad + 130), (float)(y2 + 6),
        (float)(pad + 150), (float)(y2 + th - 6), (float)(pad + 130), (float)(y2 + th - 20),
    };
    gfx_poly(cv, kite, 4, green, 220);

    const int fx = pad + 170 < w / 2 ? w / 2 : pad + 170;
    int fy = y2;
    font_text(cv, &FONT_BOLD_16, fx, fy, MINUS "3.2 " DEGREE "C", text, 256);
    fy += FONT_LINE_H(&FONT_BOLD_16);
    font_text(cv, &FONT_BOLD_27, fx, fy, "1013 hPa", text, 256);
    fy += FONT_LINE_H(&FONT_BOLD_27);
    font_text_clip(cv, &FONT_BOOK_12, fx, fy, "A name too long for its place fades out", quiet, 256, w - fx - pad);
    fy += FONT_LINE_H(&FONT_BOOK_12);
    micro_text(cv, fx, fy + 2, "OWLOS GFX 3X5", quiet, 256, 2);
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

static void draw_home(canvas_t *cv, int w, int h)
{
    owl_tile tiles[OWL_SCREEN_TILES];
    const int n = home_tiles(tiles);
    const owl_picture p = { w, h, false, false, 4, 3, tiles, n, demo_now() };
    draw_picture(cv, &p);
}

static void draw_round_clock(canvas_t *cv, int w, int h)
{
    owl_tile clock = tile_of(OWL_TILE_CLOCK, 0, 0, 1, 1, "");
    const owl_picture p = { w, h, true, false, 1, 1, &clock, 1, demo_now() };
    draw_picture(cv, &p);
}

static void draw_round_gauge(canvas_t *cv, int w, int h)
{
    owl_tile tiles[OWL_SCREEN_TILES];
    home_tiles(tiles);
    owl_tile humidity = tiles[2];
    humidity.x = 0;
    humidity.y = 0;
    const owl_picture p = { w, h, true, false, 1, 1, &humidity, 1, demo_now() };
    draw_picture(cv, &p);
}

// -- mockups for the maintainer to pick from: how a screen says its server is gone ---------------------
// The controller still draws: its own values live, the clock on its own time, every value the server sent
// it stale - dimmed, its age beside its label, as the server draws a stale value. Then:
//   a  nothing more: the ages say it
//   b  the clock's note says why, where the ages stand on the other tiles: "Offline"
//   c  a thin amber line along the top edge, no words

static void draw_offline(canvas_t *cv, int w, int h, char way)
{
    owl_tile tiles[OWL_SCREEN_TILES];
    const int n = home_tiles(tiles);
    for (int i = 0; i < n; i++) {
        if (tiles[i].kind == OWL_TILE_CLOCK) {
            if (way == 'b') {
                tiles[i].note = "Offline";
            }
            continue;
        }
        if (tiles[i].kind != OWL_TILE_TEXT) {
            tiles[i].look = OWL_LOOK_STALE;
            tiles[i].note = "12 min ago";
        }
    }
    const owl_picture p = { w, h, false, false, 4, 3, tiles, n, demo_now() };
    draw_picture(cv, &p);
    if (way == 'c') {
        gfx_fill(cv, 0, 0, w, 2, RGB(0xff, 0xc1, 0x07), 256);   // the panel's warning amber
    }
}

static void draw_offline_a(canvas_t *cv, int w, int h)
{
    draw_offline(cv, w, h, 'a');
}

static void draw_offline_b(canvas_t *cv, int w, int h)
{
    draw_offline(cv, w, h, 'b');
}

static void draw_offline_c(canvas_t *cv, int w, int h)
{
    draw_offline(cv, w, h, 'c');
}

static const scene SCENES[] = {
    { "check-480x320", 480, 320, draw_check },    // the ILI9486 and the ST7796 (3.5")
    { "check-320x240", 320, 240, draw_check },    // the ILI9341 and the ST7789 (2.8")
    { "check-240x240", 240, 240, draw_check },    // the GC9A01 (round 1.28") and the square ST7789
    { "home-480x320", 480, 320, draw_home },
    { "home-320x240", 320, 240, draw_home },
    { "clock-240x240-round", 240, 240, draw_round_clock },
    { "gauge-240x240-round", 240, 240, draw_round_gauge },
    { "offline-a-480x320", 480, 320, draw_offline_a },
    { "offline-b-480x320", 480, 320, draw_offline_b },
    { "offline-c-480x320", 480, 320, draw_offline_c },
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
