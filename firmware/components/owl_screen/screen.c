/* the screen: a dashboard laid out on a display as the Air Quality UI lays out its own. A band at the top with
 * the dashboard's name and the link to the server, then the grid of columns by rows, a small gap round and
 * between the tiles, each tile a plate in its cells. A round display keeps the grid in the square inside its
 * circle, but a screen of one tile (the clock, a single gauge) takes nearly the whole face. */
#include "owl_screen.h"

#include <math.h>
#include <string.h>

#include "look.h"
#include "tiles.h"
#include "type.h"

static int imax(int a, int b)
{
    return a > b ? a : b;
}

static int imin(int a, int b)
{
    return a < b ? a : b;
}

static int gap_of(const owl_picture *p)
{
    const int side = imin(p->w, p->h);
    return imax(2, (int)lroundf((float)side * 0.019f));
}

/* the rows of the band at the top: none on a round glass, a small display or with nothing to say */
static int band_of(const owl_picture *p)
{
    const bool named = p->name != NULL && p->name[0] != '\0';
    if (p->round || p->mono || p->h < 160 || (!named && p->link == OWL_LINK_NONE)) {
        return 0;
    }
    if (p->h >= 300) {
        return 20;
    }
    return p->h >= 200 ? 16 : 12;
}

/* where the grid stands on the glass: its edges, one cell's size and the gap between the cells */
typedef struct {
    float l;
    float t;
    float r;
    float b;
    float cell_w;
    float cell_h;
    int gap;
    int margin;
} grid_place;

/* the one tile that fills the whole grid, or -1 */
static int lone_of(const owl_picture *p)
{
    const int columns = p->columns > 0 ? p->columns : 1;
    const int rows = p->rows > 0 ? p->rows : 1;
    const int n = p->tile_n < OWL_SCREEN_TILES ? p->tile_n : OWL_SCREEN_TILES;
    return n == 1 && p->tiles[0].w >= columns && p->tiles[0].h >= rows ? 0 : -1;
}

/* where the grid goes: on a round display the square inside the circle; one tile alone takes a larger
 * square, its corners past the glass, as it keeps its words on the middle line - but a graph, whose
 * axes reach the corners, keeps to the square inside */
static void grid_of(const owl_picture *p, int lone, int band, grid_place *g)
{
    const int columns = p->columns > 0 ? p->columns : 1;
    const int rows = p->rows > 0 ? p->rows : 1;
    g->gap = gap_of(p);
    g->margin = imax(1, g->gap - 1);
    if (p->round) {
        const float side = (float)imin(p->w, p->h);
        const bool big = lone >= 0 && p->tiles[0].kind != OWL_TILE_GRAPH;
        const float inside = big ? side * 0.8f : floorf(side / 1.41421356f);
        g->l = floorf(((float)p->w - inside) / 2.0f);
        g->t = floorf(((float)p->h - inside) / 2.0f);
        g->r = g->l + inside;
        g->b = g->t + inside;
    } else {
        g->l = (float)g->margin;
        g->t = (float)(band > 0 ? band : g->margin);
        g->r = (float)(p->w - g->margin);
        g->b = (float)(p->h - g->margin);
    }
    g->cell_w = (g->r - g->l - (float)(g->gap * (columns - 1))) / (float)columns;
    g->cell_h = (g->b - g->t - (float)(g->gap * (rows - 1))) / (float)rows;
}

/* cells x, y, w by h of them, in whole pixels: x0 y0 x1 y1, x1 and y1 past the last */
static void cells_at(const grid_place *g, int x, int y, int w, int h, int16_t out[4])
{
    const float left = g->l + (float)x * (g->cell_w + (float)g->gap);
    const float top = g->t + (float)y * (g->cell_h + (float)g->gap);
    out[0] = (int16_t)lroundf(left);
    out[1] = (int16_t)lroundf(top);
    out[2] = (int16_t)lroundf(left + (float)w * g->cell_w + (float)((w - 1) * g->gap));
    out[3] = (int16_t)lroundf(top + (float)h * g->cell_h + (float)((h - 1) * g->gap));
}

void owl_screen_cell(const owl_picture *p, int x, int y, int w, int h, int16_t out[4])
{
    grid_place g;
    grid_of(p, lone_of(p), band_of(p), &g);
    cells_at(&g, x, y, w, h, out);
}

void owl_screen_plan(const owl_picture *p, owl_plan *plan)
{
    const int n = p->tile_n < OWL_SCREEN_TILES ? p->tile_n : OWL_SCREEN_TILES;
    plan->tile_n = n;
    plan->lone = lone_of(p);
    plan->band = band_of(p);
    grid_place g;
    grid_of(p, plan->lone, plan->band, &g);
    const int gap = g.gap;
    const int margin = g.margin;
    const float b = g.b;

    /* the sizes every tile shares, from one cell */
    const float side = fminf(g.cell_w, g.cell_h);
    plan->pad = imax(2, imin(14, (int)lroundf(side * 0.085f)));

    for (int i = 0; i < n; i++) {
        const owl_tile *tile = &p->tiles[i];
        int16_t at[4];
        cells_at(&g, tile->x, tile->y, tile->w, tile->h, at);
        plan->x0[i] = at[0];
        plan->y0[i] = at[1];
        plan->x1[i] = at[2];
        plan->y1[i] = at[3];
    }

    /* the rows free under each tile, to the next tile under it or to the glass's foot, a gap at most */
    for (int i = 0; i < n; i++) {
        int free = imin(gap, (int)b + margin - plan->y1[i]);
        if (p->round) {
            free = imin(gap, (int)b - plan->y1[i] + gap);
        }
        for (int j = 0; j < n; j++) {
            const bool across = plan->x0[j] < plan->x1[i] && plan->x1[j] > plan->x0[i];
            if (j != i && across && plan->y0[j] >= plan->y1[i]) {
                free = imin(free, plan->y0[j] - plan->y1[i]);
            }
        }
        plan->below[i] = (int8_t)imax(0, imin(free, 127));
    }

    /* the names twice their size where a cell is tall enough; a name with no room for that is written at its
     * size, in the middle of its row, as the Air Quality UI writes it */
    plan->title = side >= 64.0f ? 2 : 1;
}

/* the band at the top: the dashboard's name, a hatch, and the link to the server, lit while it holds */
static void band(canvas_t *cv, const owl_picture *p, const look_ink *ink, int h, int margin)
{
    if (h <= 0 || !gfx_touches(cv, 0, h - 1)) {
        return;
    }
    const int x0 = margin + 3;
    int rx = p->w - margin - 3;
    if (p->link != OWL_LINK_NONE) {
        const char *word = p->link == OWL_LINK_ONLINE ? "ONLINE" : (p->local_now == OWL_NO_TIME ? "CONNECTING" : "OFFLINE");
        const bool on = p->link == OWL_LINK_ONLINE;
        rx -= micro_width(word, 1);
        micro_text(cv, rx, h / 2 - 2, word, on ? ink->dim : ink->wait, 235, 1);
        const float dx = (float)rx - 7.0f;
        const float dy = (float)(h / 2);
        if (on) {
            if (!ink->mono) {
                gfx_glow(cv, dx, dy, 6.0f, ink->good, 120);
            }
            gfx_disc(cv, dx, dy, 2.0f, ink->good, 255);
        } else {
            gfx_ring(cv, dx, dy, 2.2f, 1.0f, ink->wait, 230);
        }
        rx -= 16;
    }
    int hx0 = x0;
    if (p->name != NULL && p->name[0] != '\0') {
        const int scale = h >= 16 ? 2 : 1;
        type_line made;
        type_line cut;
        const int room = rx - 8 - x0;
        if (type_micro(p->name, made)) {
            type_no_stop(made);
            const char *s = type_micro_cut(made, scale, room, cut);
            micro_text(cv, x0, (h - 5 * scale) / 2, s, ink->prim, 240, scale);
            hx0 = x0 + micro_width(s, scale) + 8;
        } else {
            const font_t *f = scale >= 2 ? &FONT_MEDIUM : &FONT_SMALL;
            const char *s = type_cut(f, p->name, room, cut);
            type_words(cv, f, x0, (h - 5 * scale) / 2 + 5 * scale, s, ink->prim, 240);
            hx0 = x0 + font_width(f, s) + 8;
        }
    }
    if (rx - hx0 >= 12 && !ink->mono) {
        const int hh = h >= 16 ? 6 : 4;
        gfx_hatch(cv, hx0, h / 2 - hh / 2, rx - hx0, hh, ink->quiet, 90);
    }
}

/* nothing past a round glass: the corners dark, the circle's edge smooth */
static void outside_circle(canvas_t *cv, float cx, float cy, float r)
{
    for (int row = 0; row < cv->h; row++) {
        const int y = cv->y0 + row;
        uint32_t *px = cv->px + row * cv->w;
        const float dy = (float)y + 0.5f - cy;
        if (fabsf(dy) >= r + 1.0f) {
            memset(px, 0, sizeof(uint32_t) * (size_t)cv->w);
            continue;
        }
        const float inner = fabsf(dy) < r - 1.0f ? sqrtf((r - 1.0f) * (r - 1.0f) - dy * dy) : 0.0f;
        const float outer = sqrtf((r + 1.0f) * (r + 1.0f) - dy * dy);
        for (int x = 0; x < cv->w; x++) {
            const float dx = (float)x + 0.5f - cx;
            const float ax = fabsf(dx);
            if (ax <= inner) {
                x = (int)(cx + inner - 0.5f);
                continue;
            }
            if (ax >= outer) {
                px[x] = 0;
                continue;
            }
            const float cover = r - sqrtf(dx * dx + dy * dy) + 0.5f;
            if (cover <= 0.0f) {
                px[x] = 0;
            } else if (cover < 1.0f) {
                px[x] = gfx_scale(px[x], (uint32_t)(cover * 256.0f));
            }
        }
    }
}

void owl_screen_strip(canvas_t *cv, const owl_picture *p, const owl_plan *plan)
{
    const look_ink *ink = look_of(p);
    look_background(cv, ink, p->w, p->h);
    const int gap = gap_of(p);
    band(cv, p, ink, plan->band, imax(1, gap - 1));
    tiles_art art = {
        .cv = cv,
        .picture = p,
        .ink = ink,
        .lone = plan->lone >= 0,
        .centred = plan->lone >= 0 && p->round,
        .band = plan->band > 0,
        .pad = plan->pad,
        .title = plan->title,
    };
    for (int i = 0; i < plan->tile_n; i++) {
        const tiles_cell c = { plan->x0[i], plan->y0[i], plan->x1[i] - plan->x0[i], plan->y1[i] - plan->y0[i],
                               plan->below[i] };
        if (c.w < 4 || c.h < 4) {
            continue;
        }
        /* the tile draws on its own rows and the free ones under it: nothing of it reaches the tile under it */
        canvas_t rows;
        if (!gfx_sub(cv, c.y - 1, c.y + c.h - 1 + c.below, &rows)) {
            continue;
        }
        art.cv = &rows;
        tiles_draw(&art, &p->tiles[i], c);
    }
    if (p->round) {
        const float side = (float)imin(p->w, p->h);
        outside_circle(cv, (float)p->w / 2.0f, (float)p->h / 2.0f, side / 2.0f);
    }
}
