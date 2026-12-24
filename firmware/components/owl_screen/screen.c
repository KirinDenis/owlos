/* the screen: a dashboard laid out on a display as the browser's full-screen view does
 * (server/Owlos.Render/ScreenArt.cs). Its grid of columns and rows fills the screen, a small gap round and
 * between the tiles, each tile drawn in its cells, all of them with the same small words and padding. A
 * round display keeps the grid in the square inside its circle, but a screen of one tile (the clock, a
 * single gauge) takes nearly the whole face. */
#include "owl_screen.h"

#include <math.h>

#include "shapes.h"
#include "tiles.h"

static float clampf(float v, float lo, float hi)
{
    if (v < lo) {
        return lo;
    }
    if (v > hi) {
        return hi;
    }
    return v;
}

static float gap_of(const owl_picture *p)
{
    if (p->mono) {
        return 2.0f;
    }
    const int side = p->w < p->h ? p->w : p->h;
    return fmaxf(2.0f, rintf((float)side * 0.0125f));
}

void owl_screen_plan(const owl_picture *p, owl_plan *plan)
{
    const int columns = p->columns > 0 ? p->columns : 1;
    const int rows = p->rows > 0 ? p->rows : 1;
    const int n = p->tile_n < OWL_SCREEN_TILES ? p->tile_n : OWL_SCREEN_TILES;
    plan->tile_n = n;
    plan->lone = n == 1 && p->tiles[0].w >= columns && p->tiles[0].h >= rows ? 0 : -1;

    /* where the grid goes: on a round display the square inside the circle; one tile alone takes a larger
     * square, its corners past the glass, as it keeps its words on the middle line - but a graph, whose
     * axes reach the corners, keeps to the square inside */
    const float gap = gap_of(p);
    float l;
    float t;
    float r;
    float b;
    if (p->round) {
        const float side = (float)(p->w < p->h ? p->w : p->h);
        const bool big = plan->lone >= 0 && p->tiles[0].kind != OWL_TILE_GRAPH;
        const float inside = big ? side * 0.8f : floorf(side / 1.41421356f);
        l = ((float)p->w - inside) / 2.0f;
        t = ((float)p->h - inside) / 2.0f;
        r = l + inside;
        b = t + inside;
    } else {
        l = gap;
        t = gap;
        r = (float)p->w - gap;
        b = (float)p->h - gap;
    }
    const float cell_w = (r - l - gap * (float)(columns - 1)) / (float)columns;
    const float cell_h = (b - t - gap * (float)(rows - 1)) / (float)rows;

    /* the sizes every tile shares, from one cell (server's TileSizes) */
    const float side = fminf(cell_w, cell_h);
    plan->label = clampf(rintf(fminf(cell_h * 0.13f, cell_w * 0.09f)), 8.0f, 18.0f);
    plan->pad = p->mono ? clampf(rintf(side * 0.05f), 1.0f, 5.0f) : clampf(rintf(side * 0.08f), 3.0f, 14.0f);
    plan->radius = clampf(rintf(side * 0.06f), 2.0f, 10.0f);

    for (int i = 0; i < n; i++) {
        const owl_tile *tile = &p->tiles[i];
        const float left = l + (float)tile->x * (cell_w + gap);
        const float top = t + (float)tile->y * (cell_h + gap);
        plan->x0[i] = (int16_t)rintf(left);
        plan->y0[i] = (int16_t)rintf(top);
        plan->x1[i] = (int16_t)rintf(left + (float)tile->w * cell_w + (float)(tile->w - 1) * gap);
        plan->y1[i] = (int16_t)rintf(top + (float)tile->h * cell_h + (float)(tile->h - 1) * gap);
    }
}

void owl_screen_strip(canvas_t *cv, const owl_picture *p, const owl_plan *plan)
{
    const tiles_ink *ink = p->mono ? &TILES_MONO : &TILES_COLOUR;
    gfx_fill(cv, 0, cv->y0, cv->w, cv->h, ink->back, 256);
    tiles_art art = {
        .cv = cv,
        .picture = p,
        .ink = ink,
        .alone = plan->lone >= 0,
        .centred = plan->lone >= 0 && p->round,
        .label = plan->label,
        .pad = plan->pad,
        .radius = plan->radius,
    };
    for (int i = 0; i < plan->tile_n; i++) {
        if (plan->x1[i] - plan->x0[i] < 4 || plan->y1[i] - plan->y0[i] < 4) {
            continue;
        }
        /* the tile draws on its own rows only: nothing of it reaches the tile under it */
        canvas_t rows;
        if (!gfx_sub(cv, plan->y0[i], plan->y1[i] - 1, &rows)) {
            continue;
        }
        art.cv = &rows;
        tiles_draw(&art, &p->tiles[i], (float)plan->x0[i], (float)plan->y0[i], (float)plan->x1[i], (float)plan->y1[i]);
    }
    if (p->round) {
        /* nothing past the glass: the corners stay dark */
        const float side = (float)(p->w < p->h ? p->w : p->h);
        shape_outside_circle(cv, (float)p->w / 2.0f, (float)p->h / 2.0f, side / 2.0f, ink->back);
    }
}
