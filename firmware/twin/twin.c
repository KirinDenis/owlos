/* owltwin: the screen a controller draws itself, drawn in the panel with the controller's own C
 * (docs/ARCHITECTURE.md 11.3): owl_built, owl_screen and owl_gfx as the firmware builds them, and owl_proto's
 * node, built for WebAssembly (BUILD.BAT) into server/web/twin. The page hands it what the controller has:
 * the bytes of its wiring and of the screen (docs/PROTOCOL.md 6, 8.1), what the server sends it for the
 * screen - the other controllers' values and the histories (8.2, 8.3) - and its own values as the server
 * last heard them. It draws the picture the controller would draw, in RGBA for a canvas, each pixel widened
 * from 5-6-5 as the server widens its own (server/Owlos.Render/Rgb565.cs) - on a one-colour display lit or
 * dark, as its driver lights it (gfx_lit565). One screen an instance.
 * It builds on the PC too, with no Emscripten, for firmware/pc's checks. */
#include <stdbool.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

#include "owl_built.h"
#include "owl_node.h"
#include "owl_proto.h"
#include "owl_values.h"
#include "owl_wiring.h"
#include "twin.h"

#ifdef __EMSCRIPTEN__
#include <emscripten.h>
#define TWIN EMSCRIPTEN_KEEPALIVE
#else
#define TWIN
#endif

#define ROWS 16                 /* a strip of rows, as a board draws it */
#define WIDEST 1024             /* the widest display's row */

static owl_node s_node;
static owl_built_run s_run = { .place = -1 };
static owl_built_frame s_frame;
static bool s_screen;           /* a screen came */
static int64_t s_read_ms[OWL_MAX_DEVICES];  /* each device's last reading as the server heard it, Unix ms; 0: none */
static uint32_t s_work[WIDEST * ROWS];
static uint16_t s_out[WIDEST * ROWS];
static uint8_t *s_rgba;
static size_t s_rgba_size;
static size_t s_at;             /* the pixels of s_rgba drawn so far */

/* the screen's display in the wiring: its place, and the screen draws itself on it */
static void wire(void)
{
    s_run.place = -1;
    s_run.itself = false;
    if (s_screen) {
        owl_built_wire(&s_run, 1, &s_node);
    }
}

TWIN int twin_wiring(const uint8_t *bytes, int n)
{
    owl_wiring wiring;
    if (n < 0 || !owl_wiring_decode(bytes, (size_t)n, &wiring)) {
        return 0;
    }
    memset(&s_node, 0, sizeof s_node);
    s_node.wiring = wiring;
    owl_node_build(&s_node);
    memset(s_read_ms, 0, sizeof s_read_ms);
    wire();
    return 1;
}

TWIN int twin_screen(const uint8_t *bytes, int n)
{
    owl_built_forget(&s_run);
    s_screen = n > 0 && owl_built_from(&s_run.screen, bytes, (size_t)n);
    s_run.signature = 0;
    wire();
    return s_screen ? 1 : 0;
}

TWIN int twin_value(const char *device, const char *name, const char *text, double at_ms)
{
    const int i = owl_values_find(&s_node.values, device, name);
    if (i < 0) {
        return 0;
    }
    const owl_value *v = &s_node.values.items[i];
    switch (v->type) {
    case OWL_INT:
        owl_values_set_int(&s_node.values, i, (int32_t)strtol(text, NULL, 10));
        break;
    case OWL_FLOAT:
        owl_values_set_float(&s_node.values, i, strtof(text, NULL));
        break;
    case OWL_BOOL:
        owl_values_set_bool(&s_node.values, i, strcmp(text, "true") == 0 || strcmp(text, "1") == 0);
        break;
    default:
        owl_values_set_text(&s_node.values, i, text);
        break;
    }
    /* a device's age is its readings', not its state's: one in trouble says so when the trouble came */
    const int64_t at = (int64_t)at_ms;
    if (strcmp(name, "state") != 0 && v->owner < OWL_MAX_DEVICES && at > s_read_ms[v->owner]) {
        s_read_ms[v->owner] = at;
    }
    return 1;
}

TWIN int twin_values(const uint8_t *bytes, int n, double utc_ms)
{
    return n > 0 && owl_built_take_values(&s_run, bytes, (size_t)n, (int64_t)utc_ms) == OWL_DONE_KEPT ? 1 : 0;
}

TWIN int twin_histories(const uint8_t *bytes, int n)
{
    return n > 0 && owl_built_take_histories(&s_run, bytes, (size_t)n) == OWL_DONE_KEPT ? 1 : 0;
}

TWIN void twin_forget(void)
{
    owl_built_forget(&s_run);
    s_run.again = true;
}

TWIN int twin_due(double utc_ms, int online)
{
    int w;
    int h;
    if (s_run.place < 0 || !owl_node_display_size(&s_node, s_run.place, &w, &h) || w > WIDEST) {
        return 0;
    }
    const int64_t utc = (int64_t)utc_ms;
    int32_t ages[OWL_MAX_DEVICES];
    for (int d = 0; d < OWL_MAX_DEVICES; d++) {
        if (s_read_ms[d] == 0) {
            ages[d] = -1;
        } else {
            const int64_t s = (utc - s_read_ms[d]) / 1000;
            ages[d] = s < 0 ? 0 : s > INT32_MAX ? INT32_MAX : (int32_t)s;
        }
    }
    s_frame.picture.w = w;
    s_frame.picture.h = h;
    s_frame.picture.round = s_node.driver[s_run.place]->round != 0;
    s_frame.picture.mono = s_node.driver[s_run.place]->mono != 0;
    return owl_built_due(&s_run, &s_node, ages, utc, online != 0, &s_frame) ? 1 : 0;
}

TWIN int twin_width(void)
{
    return s_frame.picture.w;
}

TWIN int twin_height(void)
{
    return s_frame.picture.h;
}

TWIN int twin_round(void)
{
    return s_frame.picture.round ? 1 : 0;
}

/* a strip of 5-6-5 pixels into the picture's RGBA, widened as the server widens its own; one colour: lit or dark */
static void put(void *ctx, const uint16_t *px, size_t n)
{
    (void)ctx;
    for (size_t i = 0; i < n && s_at < s_rgba_size / 4; i++, s_at++) {
        uint8_t *o = s_rgba + s_at * 4;
        o[3] = 255;
        if (s_frame.picture.mono) {
            /* a one-colour panel: each pixel lit or dark, as its driver lights it */
            const uint8_t lit = gfx_lit565(px[i]) ? 255 : 0;
            o[0] = lit;
            o[1] = lit;
            o[2] = lit;
            continue;
        }
        const unsigned r = ((unsigned)px[i] >> 11) & 0x1Fu;
        const unsigned g = ((unsigned)px[i] >> 5) & 0x3Fu;
        const unsigned b = (unsigned)px[i] & 0x1Fu;
        o[0] = (uint8_t)((r << 3) | (r >> 2));
        o[1] = (uint8_t)((g << 2) | (g >> 4));
        o[2] = (uint8_t)((b << 3) | (b >> 2));
    }
}

TWIN const uint8_t *twin_draw(void)
{
    const size_t size = (size_t)s_frame.picture.w * (size_t)s_frame.picture.h * 4;
    if (size == 0 || s_frame.picture.w > WIDEST) {
        return NULL;
    }
    if (size != s_rgba_size) {
        free(s_rgba);
        s_rgba = (uint8_t *)malloc(size);
        s_rgba_size = s_rgba != NULL ? size : 0;
        if (s_rgba == NULL) {
            return NULL;
        }
    }
    s_at = 0;
    owl_built_draw(&s_frame.picture, s_work, s_out, WIDEST * ROWS, put, NULL);
    s_run.signature = s_frame.signature;
    s_run.again = false;
    return s_rgba;
}

TWIN int twin_cells(int16_t *out, int most)
{
    const owl_picture *p = &s_frame.picture;
    if (out == NULL || p->w <= 0 || p->h <= 0 || p->tiles == NULL) {
        return 0;
    }
    const int columns = p->columns > 0 ? p->columns : 1;
    const int rows = p->rows > 0 ? p->rows : 1;
    static owl_plan plan;
    owl_screen_plan(p, &plan);
    const int n = 3 + columns * rows * 4 + plan.tile_n * 8;
    if (n > most) {
        return 0;
    }
    int at = 0;
    out[at++] = (int16_t)columns;
    out[at++] = (int16_t)rows;
    out[at++] = (int16_t)plan.tile_n;
    for (int y = 0; y < rows; y++) {
        for (int x = 0; x < columns; x++) {
            owl_screen_cell(p, x, y, 1, 1, &out[at]);
            at += 4;
        }
    }
    for (int i = 0; i < plan.tile_n; i++) {
        out[at++] = p->tiles[i].x;
        out[at++] = p->tiles[i].y;
        out[at++] = p->tiles[i].w;
        out[at++] = p->tiles[i].h;
        out[at++] = plan.x0[i];
        out[at++] = plan.y0[i];
        out[at++] = plan.x1[i];
        out[at++] = plan.y1[i];
    }
    return at;
}
