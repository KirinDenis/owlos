#include "tiles.h"

#include <math.h>
#include <stdio.h>
#include <string.h>

#include "hud.h"
#include "plot.h"
#include "type.h"
#include "words.h"

/* one tile at a time uses these: words made for MICRO, and cut */
static type_line s_made;
static type_line s_cut;
static type_line s_lines[4];

static int imax(int a, int b)
{
    return a > b ? a : b;
}

static int imin(int a, int b)
{
    return a < b ? a : b;
}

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

/* an alpha as the display can show it: on one colour, what is drawn faint is not drawn, the rest is lit */
static int al(const tiles_art *art, int a)
{
    if (!art->ink->mono) {
        return a;
    }
    return a >= 128 ? 256 : 0;
}

/* -- words ---------------------------------------------------------------------------------------------- */

/* the words into a smaller room, cut at its end: a scale's numbers are a few figures, their room a few more */
static void keep(char *to, int size, const char *from)
{
    int i = 0;
    for (; i < size - 1 && from[i] != '\0'; i++) {
        to[i] = from[i];
    }
    to[i] = '\0';
}

/* words set for a line: in MICRO at a scale, or in Cascadia where MICRO cannot write them */
typedef struct {
    bool micro;
    int scale;
    const font_t *font;
    const char *text;
    int w;
} line_set;

/* the words in width: MICRO at scale, at 1 when shrink and they do not fit at scale, cut when even then; in
 * Cascadia (MEDIUM for a scale of 2, SMALL for 1) when MICRO cannot write them. A HUD writes no full stop */
static line_set set_words(const char *utf8, int scale, bool shrink, int width, type_line made, type_line cut)
{
    line_set s = { 0 };
    if (type_micro(utf8, made)) {
        type_no_stop(made);
        s.micro = true;
        s.scale = scale;
        if (shrink && scale > 1 && micro_width(made, scale) > width) {
            s.scale = 1;
        }
        s.text = type_micro_cut(made, s.scale, width, cut);
        s.w = micro_width(s.text, s.scale);
        return s;
    }
    s.font = scale >= 2 ? &FONT_MEDIUM : &FONT_SMALL;
    s.text = type_cut(s.font, utf8, width, cut);
    s.w = font_width(s.font, s.text);
    return s;
}

/* the words of s in a row as high as MICRO at row_scale, its top at y: a smaller MICRO in its middle, Cascadia
 * on its foot */
static void draw_set(const tiles_art *art, const line_set *s, int x, int y, int row_scale, uint32_t c, int a)
{
    if (s->text == NULL || s->text[0] == '\0') {
        return;
    }
    if (s->micro) {
        const int drop = (5 * row_scale - 5 * s->scale + 1) / 2;
        micro_text(art->cv, x, y + drop, s->text, c, al(art, a), s->scale);
        return;
    }
    type_words(art->cv, s->font, x, y + 5 * row_scale, s->text, c, al(art, a));
}

/* the width of words as set_words writes them whole at scale */
static int words_w(const char *utf8, int scale)
{
    if (utf8[0] == '\0') {
        return 0;
    }
    return set_words(utf8, scale, false, 1 << 14, s_made, s_cut).w;
}

/* the row of a tile's name: the name on the left, the note on the right, both twice their size where both
 * fit so, else both at their size - the name cut, never the note's room taken; returns the row's foot */
static int title_row(const tiles_art *art, tiles_cell c, const char *name, const char *note, uint32_t note_ink)
{
    const int x = c.x + art->pad;
    const int y = c.y + art->pad;
    const int width = c.w - 2 * art->pad;
    const int rs = art->title;
    int scale = rs;
    if (scale > 1 && words_w(name, scale) + (note[0] != '\0' ? 8 + words_w(note, scale) : 0) > width) {
        scale = 1;
    }
    int taken = 0;
    if (note[0] != '\0') {
        const line_set n = set_words(note, scale, false, width / 2, s_made, s_cut);
        draw_set(art, &n, x + width - n.w, y, rs, note_ink, 230);
        taken = n.w + 8;
    }
    if (name[0] != '\0') {
        const line_set s = set_words(name, scale, false, width - taken, s_made, s_cut);
        const int at = art->centred && taken == 0 ? c.x + (c.w - s.w) / 2 : x;
        draw_set(art, &s, at, y, rs, art->ink->prim, 235);
    }
    return y + 5 * rs;
}

/* the top of the row of words at a tile's foot, in MICRO */
static int foot_y(const tiles_art *art, tiles_cell c)
{
    return c.y + c.h - (art->pad + 1) / 2 - 5;
}

/* the words without the unit at their end, into out, when they end with it: "Day 20.1 to 22.5" */
static const char *without_unit(const char *words, const char *unit, type_line out)
{
    const size_t n = strlen(words);
    const size_t u = unit != NULL ? strlen(unit) : 0;
    if (u == 0 || n <= u + 1 || n >= TYPE_LINE || strcmp(words + n - u, unit) != 0 || words[n - u - 1] != ' ') {
        return words;
    }
    memcpy(out, words, n - u - 1);
    out[n - u - 1] = '\0';
    return out;
}

/* words at the foot; marked: a hollow ring before them, a thing on its way. Too long for the row, they lose
 * the unit at their end (unit: NULL none) before they are cut */
static void foot_row(const tiles_art *art, tiles_cell c, const char *words, uint32_t colour, bool marked,
                     const char *unit)
{
    if (words[0] == '\0') {
        return;
    }
    int x = c.x + art->pad;
    const int y = foot_y(art, c);
    int width = c.w - 2 * art->pad;
    if (marked) {
        width -= 8;
    }
    type_line shorter;
    line_set s = set_words(words, 1, false, width, s_made, s_cut);
    if (s.text == s_cut) {
        const char *w = without_unit(words, unit, shorter);
        if (w != words) {
            s = set_words(w, 1, false, width, s_made, s_cut);
        }
    }
    if (art->centred) {
        x = c.x + (c.w - s.w - (marked ? 8 : 0)) / 2;
    }
    if (marked) {
        gfx_ring(art->cv, (float)x + 2.0f, (float)y + 2.0f, 2.0f, 1.0f, colour, al(art, 230));
        x += 8;
    }
    draw_set(art, &s, x, y, 1, colour, 230);
}

/* words in lines from top down, as many as there is room for above the foot: why a tile shows nothing */
static void why_rows(const tiles_art *art, tiles_cell c, const char *words, int top, uint32_t colour)
{
    if (words[0] == '\0') {
        return;
    }
    const int width = c.w - 2 * art->pad;
    const int bottom = c.y + c.h - (art->pad + 1) / 2;
    int most = (bottom - top + 3) / 8;
    most = imin(most, 4);
    if (most < 1) {
        return;
    }
    if (!type_micro(words, s_made)) {
        const line_set s = set_words(words, 1, false, width, s_made, s_cut);
        draw_set(art, &s, c.x + art->pad, top, 1, colour, 225);
        return;
    }
    type_no_stop(s_made);
    const int n = type_micro_wrap(s_made, 1, width, s_lines, most);
    for (int i = 0; i < n; i++) {
        const int w = micro_width(s_lines[i], 1);
        const int x = art->centred ? c.x + (c.w - w) / 2 : c.x + art->pad;
        micro_text(art->cv, x, top + 8 * i, s_lines[i], colour, al(art, 225), 1);
    }
}

/* what a tile's number is sized for, so that it keeps one size while it changes: three figures and a point,
 * and a gauge's two; a value in words as long as "No motion", the longest of a bool's words */
#define NUMBER_LEAST "88.8"
#define GAUGE_LEAST "88"
#define WORDS_LEAST "No motion"

/* the golden line a tile's number stands on: 0.618 of the way down */
static int gold(tiles_cell c)
{
    return c.y + (int)lroundf((float)c.h * 0.618f);
}

/* the room between the name's row and the number */
static int number_gap(tiles_cell c)
{
    return imax(3, (int)lroundf((float)c.h * 0.045f));
}

/* the decimals a value is written with: "21.6" one */
static int decimals_of(const char *value)
{
    const char *point = strchr(value, '.');
    if (point == NULL) {
        return 0;
    }
    int n = 0;
    for (const char *s = point + 1; *s >= '0' && *s <= '9'; s++) {
        n++;
    }
    return n;
}

static bool on_its_way(const owl_tile *t)
{
    return t->look == OWL_LOOK_PENDING || t->look == OWL_LOOK_WAITING;
}

/* the colour of a number as its value stands: read first while it is to be trusted, dimmed while not */
static uint32_t number_ink(const tiles_art *art, const owl_tile *t)
{
    return t->look == OWL_LOOK_LIVE || t->look == OWL_LOOK_WAITING ? art->ink->focus : art->ink->dim;
}

/* the colour of a history: the instrument's, quieter when it is no longer coming */
static uint32_t history_ink(const tiles_art *art, const owl_tile *t)
{
    return t->look == OWL_LOOK_LIVE || t->look == OWL_LOOK_WAITING ? art->ink->prim : art->ink->dim;
}

/* the steps of a history still in its span from now: one that ends late_s before now has lost its first ones */
static int shown_points(const owl_tile *t, const owl_point **first)
{
    const int n = t->series_n < OWL_SERIES_MAX ? (int)t->series_n : OWL_SERIES_MAX;
    int gone = 0;
    while (gone < n && t->series[gone].at < t->late_s) {
        gone++;
    }
    *first = t->series + gone;
    return n - gone;
}

/* -- the day under a value ------------------------------------------------------------------------------ */

static void day_line(const tiles_art *art, const owl_tile *t, int x0, int y0, int x1, int y1)
{
    const owl_point *p;
    const int n = shown_points(t, &p);
    if (n < 1 || !gfx_touches(art->cv, y0 - 8, y1 + 8)) {
        return;
    }
    plot_box b = { (float)x0, (float)x1, (float)y0, (float)y1, (float)(t->span_s > 0 ? t->span_s : 86400), 0.0f, 1.0f,
                   (float)t->late_s };
    const uint32_t colour = history_ink(art, t);
    if (t->is_bool) {
        plot_columns(art->cv, art->ink, &b, p, n, colour);
        gfx_hline(art->cv, x0, x1, y1, art->ink->quiet, al(art, 200));
        return;
    }
    float lo;
    float hi;
    plot_range(p, n, &lo, &hi);
    /* the least the line spans: a flat day stays flat, its noise is not blown up to the tile's height */
    const float least = fmaxf(powf(10.0f, 1.0f - (float)decimals_of(t->value)), fabsf(lo + hi) * 0.025f);
    if (hi - lo < least) {
        const float mid = (lo + hi) / 2.0f;
        lo = mid - least / 2.0f;
        hi = mid + least / 2.0f;
    }
    b.lo = lo;
    b.hi = hi;
    const plot_style st = { colour, 1.4f, 55, 0 };
    float lx;
    float ly;
    const bool last = plot_line(art->cv, art->ink, &b, p, n, &st, &lx, &ly);
    gfx_hline(art->cv, x0, x1, y1, art->ink->quiet, al(art, 200));
    if (last) {
        plot_now(art->cv, art->ink, lx, ly, 1.9f, colour);
    }
}

/* -- the kinds ------------------------------------------------------------------------------------------ */

/* a value: its number or its words on the golden line with its unit, its day under it, the day in words at
 * the foot; with no value, "--" and why */
static void value_tile(const tiles_art *art, const owl_tile *t, tiles_cell c)
{
    const look_ink *ink = art->ink;
    const int width = c.w - 2 * art->pad;
    const int base = gold(c);
    const int height = base - (c.y + art->pad + 5 * art->title) - number_gap(c);
    const bool none = t->look == OWL_LOOK_MISSING || t->value[0] == '\0';
    const bool number = !none && type_is_number(t->value);

    /* the number, or the words, as big as the room */
    const char *shown = none ? "--" : t->value;
    const font_t *f;
    int nw;
    if (none || number) {
        f = type_number_font(shown, NUMBER_LEAST, width, height);
        nw = type_number_w(f, shown);
    } else {
        f = type_words_font(t->value, WORDS_LEAST, width, height);
        shown = type_cut(f, t->value, width, s_cut);
        nw = font_width(f, shown);
    }
    const font_t *uf = type_unit_font(f);
    const int gap = imax(3, type_figure_w(f) / 5);
    const int uw = !none && t->unit[0] != '\0' ? font_width(uf, t->unit) : 0;
    const bool beside = uw > 0 && nw + gap + uw <= width;
    int x = c.x + art->pad;
    if (art->centred) {
        x = c.x + (c.w - nw - (beside ? gap + uw : 0)) / 2;
    }
    if (none) {
        type_number(art->cv, f, x, base, shown, ink->quiet, al(art, 210));
    } else if (number) {
        type_number(art->cv, f, x, base, shown, number_ink(art, t), 255);
    } else {
        type_words(art->cv, f, x, base, shown, number_ink(art, t), 255);
    }
    if (beside) {
        type_words(art->cv, uf, x + nw + gap, base, t->unit, ink->dim, al(art, 235));
    }

    /* the name's row; a unit with no room beside its number goes up to it, an age there down to the foot */
    const char *note = t->note;
    uint32_t note_ink = ink->wait;
    const char *foot = t->foot;
    uint32_t foot_ink = on_its_way(t) ? ink->wait : ink->dim;
    if (uw > 0 && !beside) {
        if (note[0] != '\0') {
            foot = note;
            foot_ink = ink->wait;
        }
        note = t->unit;
        note_ink = ink->dim;
    }
    title_row(art, c, t->label, note, note_ink);

    const int fy = foot_y(art, c);
    if (none && t->look != OWL_LOOK_PENDING) {
        why_rows(art, c, t->foot, base + 6, ink->dim);
        return;
    }
    const bool has_foot = foot[0] != '\0' && fy - base >= 8;
    if (!on_its_way(t) && t->series_n > 0) {
        const int y0 = base + imax(4, (int)lroundf((float)c.h * 0.064f));
        const int y1 = (has_foot ? fy : c.y + c.h - art->pad / 2) - 5;
        if (y1 - y0 >= 8) {
            day_line(art, t, c.x + art->pad, y0, c.x + c.w - art->pad - 2, y1);
        }
    }
    if (has_foot) {
        foot_row(art, c, foot, foot_ink, on_its_way(t), t->unit);
    }
}

/* where a gauge's ring goes: under the name, as big as the cell lets it be, its foot past the cell's edge into
 * the rows free under it; on a round display alone, round the middle of the glass */
typedef struct {
    float cx;
    float cy;
    float r;
    bool ok;
} gauge_geo;

static gauge_geo gauge_of(const tiles_art *art, const owl_tile *t, tiles_cell c)
{
    gauge_geo g = { 0 };
    g.cx = (float)c.x + (float)c.w / 2.0f;
    if (art->centred) {
        g.r = floorf(fminf((float)c.w, (float)c.h) / 2.0f) - 6.0f;
        g.cy = (float)c.y + (float)c.h / 2.0f;
    } else {
        const int top = c.y + art->pad + 5 * art->title + 3;
        const int bottom = c.y + c.h + c.below - 3;
        g.r = floorf(fminf((float)(bottom - top) / 2.0f, (float)c.w / 2.0f - 18.0f));
        g.cy = (float)top + g.r;
    }
    g.ok = g.r >= 14.0f && t->has_number && t->look != OWL_LOOK_MISSING && t->max > t->min;
    return g;
}

static void gauge_tile(const tiles_art *art, const owl_tile *t, tiles_cell c)
{
    const gauge_geo g = gauge_of(art, t, c);
    if (!g.ok) {
        value_tile(art, t, c);
        return;
    }
    const look_ink *ink = art->ink;
    const char *note = t->note[0] != '\0' ? t->note : (on_its_way(t) ? t->foot : "");
    if (art->centred) {
        /* the name inside the ring, over the number */
        const line_set s = set_words(t->label, art->title, true, (int)(g.r * 1.2f), s_made, s_cut);
        draw_set(art, &s, (int)lroundf(g.cx) - s.w / 2, (int)lroundf(g.cy - g.r * 0.55f), art->title, ink->prim, 235);
    } else {
        title_row(art, c, t->label, note, ink->wait);
    }
    if (!gfx_touches(art->cv, (int)(g.cy - g.r - 8.0f), (int)(g.cy + g.r + 8.0f))) {
        return;
    }
    const float r = g.r;
    const float k = r / 38.0f;
    hud_bezel(art->cv, ink, g.cx, g.cy, r);
    hud_ticks(art->cv, ink, g.cx, g.cy, r, t->min, t->max, hud_step(t->max - t->min, 6), 1);
    const float r0 = r - 13.0f * k;
    const float r1 = r - 8.5f * k;
    hud_track(art->cv, ink, g.cx, g.cy, r0, r1);
    const float share = clampf((t->number - t->min) / (t->max - t->min), 0.0f, 1.0f);
    hud_arc(art->cv, ink, g.cx, g.cy, r0, r1, 0.0f, share, history_ink(art, t));

    /* the number in the middle in the tiles' own figures where they clear the track, its unit under it, the
     * scale's ends beside its ends */
    const font_t *f = type_number_font_round(t->value, GAUGE_LEAST, r0 - 1.0f);
    const int nw = type_number_w(f, t->value);
    const int base = (int)lroundf(g.cy) + type_figure_h(f) / 2 - 1;
    type_number(art->cv, f, (int)lroundf(g.cx) - nw / 2, base, t->value, number_ink(art, t), 255);
    if (t->unit[0] != '\0') {
        const line_set u = set_words(t->unit, r >= 60.0f ? 2 : 1, false, (int)(r0 * 1.4f), s_made, s_cut);
        draw_set(art, &u, (int)lroundf(g.cx) - u.w / 2, (int)lroundf(g.cy + r * 0.42f), u.scale, ink->dim, 230);
    }
    char lo[24];
    char hi[24];
    words_number(t->min, t->unit_code, lo, (int)sizeof lo);
    words_number(t->max, t->unit_code, hi, (int)sizeof hi);
    const float e = r * 0.7071f;
    if (type_micro(lo, s_made)) {
        micro_text(art->cv, (int)lroundf(g.cx - e) - 4 - micro_width(s_made, 1), (int)lroundf(g.cy + e) - 3, s_made, ink->dim,
                   al(art, 230), 1);
    }
    if (type_micro(hi, s_made)) {
        micro_text(art->cv, (int)lroundf(g.cx + e) + 5, (int)lroundf(g.cy + e) - 3, s_made, ink->dim, al(art, 230), 1);
    }
}

static void dashed_v(const tiles_art *art, int x, int y0, int y1, uint32_t c, int a)
{
    for (int y = y0; y <= y1; y += 4) {
        gfx_vline(art->cv, x, y, y + 1 < y1 ? y + 1 : y1, c, al(art, a));
    }
}

static void dashed_h(const tiles_art *art, int x0, int x1, int y, uint32_t c, int a)
{
    for (int x = x0; x <= x1; x += 4) {
        gfx_hline(art->cv, x, x + 1 < x1 ? x + 1 : x1, y, c, al(art, a));
    }
}

/* the graph: the Air Quality UI's big plot. The scale's numbers on the left, the hours under it by the
 * display's clock, the line with its glow, the highest point ringed and said, now a lit point at the right */
static void graph_tile(const tiles_art *art, const owl_tile *t, tiles_cell c)
{
    const look_ink *ink = art->ink;
    const int row = title_row(art, c, t->label, t->note[0] != '\0' ? t->note : t->span,
                              t->note[0] != '\0' ? ink->wait : ink->dim);
    const owl_point *p;
    const int n = shown_points(t, &p);
    const int py0 = row + 12;
    int py1 = c.y + c.h - 2 * art->pad - 8;
    bool times = art->picture->local_now != OWL_NO_TIME && t->span_s > 0;
    if (py1 - py0 < 24) {
        py1 = c.y + c.h - art->pad - 2;
        times = false;
    }
    if (py1 - py0 < 10 || !gfx_touches(art->cv, py0 - 16, py1 + 16)) {
        return;
    }

    /* the scale: marks a person reads at once, from below the lowest to above the highest */
    double marks[16];
    int count = 0;
    if (t->is_bool) {
        marks[0] = 0.0;
        marks[1] = 0.5;
        marks[2] = 1.0;
        count = 3;
    } else if (n > 0) {
        float lo;
        float hi;
        plot_range(p, n, &lo, &hi);
        const float pad = hi - lo > 1e-6f ? (hi - lo) * 0.08f : fmaxf(fabsf(lo) * 0.05f, 0.5f);
        const int about = imax(2, imin(5, (py1 - py0) / 22));
        count = words_ticks((double)(lo - pad), (double)(hi + pad), about, marks, 16);
    }
    char words[16][24];
    int lw = 0;
    const int decimals = count > 1 ? words_tick_decimals(marks[1] - marks[0]) : 0;
    for (int i = 0; i < count; i++) {
        if (t->is_bool) {
            snprintf(words[i], sizeof words[i], "%d", (int)lround(marks[i] * 100.0));
        } else {
            words_fixed(marks[i], decimals, words[i], (int)sizeof words[i]);
        }
        type_micro(words[i], s_made);
        keep(words[i], (int)sizeof words[i], s_made);
        lw = imax(lw, micro_width(words[i], 1));
    }
    const int px0 = c.x + art->pad + lw + 7;
    const int px1 = c.x + c.w - art->pad - 2;
    if (px1 - px0 < 24) {
        return;
    }
    if (!ink->mono) {
        gfx_fill(art->cv, px0, py0, px1 - px0 + 1, py1 - py0 + 1, ink->bg0, 110);
    }
    if (n == 0 || count < 2) {
        const char *why = t->foot[0] != '\0' ? t->foot : "No readings in this span";
        const uint32_t colour = ink->dim;
        if (type_micro(why, s_made)) {
            type_no_stop(s_made);
            const int scale = micro_width(s_made, 2) <= (px1 - px0) * 2 - 16 ? 2 : 1;
            const int nl = type_micro_wrap(s_made, scale, px1 - px0 - 8, s_lines, 3);
            const int step = 8 * scale;
            const int top = (py0 + py1) / 2 - (nl * step - 3 * scale) / 2;
            for (int i = 0; i < nl; i++) {
                micro_text(art->cv, (px0 + px1) / 2 - micro_width(s_lines[i], scale) / 2, top + step * i, s_lines[i], colour,
                           al(art, 225), scale);
            }
        } else {
            const line_set s = set_words(why, 1, false, px1 - px0 - 8, s_made, s_cut);
            draw_set(art, &s, (px0 + px1) / 2 - s.w / 2, (py0 + py1) / 2 - 3, 1, colour, 225);
        }
        gfx_hline(art->cv, px0, px1, py1, ink->quiet, al(art, 200));
        gfx_vline(art->cv, px0, py0, py1, ink->quiet, al(art, 200));
        return;
    }

    const plot_box b = { (float)px0, (float)px1, (float)py0, (float)py1, (float)t->span_s, (float)marks[0],
                         (float)marks[count - 1], (float)t->late_s };
    for (int i = 0; i < count; i++) {
        const int gy = (int)lroundf(plot_y(&b, (float)marks[i]));
        if (i > 0) {
            dashed_h(art, px0, px1, gy, ink->quiet, 80);
        }
        micro_text(art->cv, px0 - 4 - micro_width(words[i], 1), gy - 2, words[i], ink->dim, al(art, 230), 1);
    }
    /* the unit over the scale's numbers, where there is room */
    const char *unit = t->is_bool ? "%" : t->unit;
    if (unit[0] != '\0' && py0 - 9 >= row + 1 && type_micro(unit, s_made)) {
        micro_text(art->cv, px0 - 4 - micro_width(s_made, 1), py0 - 9, s_made, ink->dim, al(art, 230), 1);
    }

    /* the hours, on whole hours of the display's clock, and now */
    if (times) {
        const int64_t to = art->picture->local_now;
        const int64_t from = to - t->span_s;
        const int about = imax(2, imin(6, (px1 - px0) / 48));
        words_time at[16];
        const int nt = words_times(from, to, about, at, 16);
        for (int i = 0; i < nt; i++) {
            const float share = (float)(at[i].at - from) / (float)t->span_s;
            if (share < 0.06f || share > 0.88f) {
                continue;
            }
            const int gx = px0 + (int)lroundf(share * (float)(px1 - px0));
            dashed_v(art, gx, py0, py1, ink->quiet, 70);
            if (type_micro(at[i].words, s_made)) {
                micro_text(art->cv, gx - micro_width(s_made, 1) / 2, py1 + 5, s_made, ink->dim, al(art, 230), 1);
            }
        }
        micro_text(art->cv, px1 - micro_width("NOW", 1) + 1, py1 + 5, "NOW", ink->focus, al(art, 235), 1);
    }

    /* the history: a bool's columns, a number's line over its band and its glow */
    const uint32_t colour = history_ink(art, t);
    float lx = 0.0f;
    float ly = 0.0f;
    bool last = false;
    if (t->is_bool) {
        plot_columns(art->cv, ink, &b, p, n, colour);
    } else {
        const plot_style st = { colour, 1.8f, 70, 44 };
        last = plot_line(art->cv, ink, &b, p, n, &st, &lx, &ly);
    }
    gfx_hline(art->cv, px0, px1, py1, ink->quiet, al(art, 200));
    gfx_vline(art->cv, px0, py0, py1, ink->quiet, al(art, 200));
    if (!last) {
        return;
    }

    /* the highest, ringed and said, unless it is now: then the point of now is it */
    int top = 0;
    for (int i = 1; i < n; i++) {
        if (p[i].avg > p[top].avg) {
            top = i;
        }
    }
    if (top < n - 3) {
        const float tx = plot_x(&b, (float)p[top].at);
        const float ty = plot_y(&b, p[top].avg);
        gfx_ring(art->cv, tx, ty, 3.4f, 1.2f, ink->focus, al(art, 230));
        char peak[24];
        words_number(p[top].avg, t->unit_code, peak, (int)sizeof peak);
        if (type_micro(peak, s_made)) {
            if (ty - 13.0f >= (float)py0 + 1.0f) {
                micro_text(art->cv, (int)lroundf(tx) - micro_width(s_made, 1) / 2, (int)lroundf(ty) - 12, s_made, ink->focus,
                           al(art, 240), 1);
            } else {
                micro_text(art->cv, (int)lroundf(tx) - 7 - micro_width(s_made, 1), (int)lroundf(ty) - 2, s_made, ink->focus,
                           al(art, 240), 1);
            }
        }
    }
    plot_now(art->cv, ink, lx, ly, 2.6f, colour);
}

/* a switch: drawn on or off on the golden line, its word beside it, the day under it, the share of it on */
static void switch_tile(const tiles_art *art, const owl_tile *t, tiles_cell c)
{
    if (t->look == OWL_LOOK_MISSING) {
        value_tile(art, t, c);
        return;
    }
    const look_ink *ink = art->ink;
    title_row(art, c, t->label, t->note, ink->wait);
    const int base = gold(c);
    const bool on = t->on == 1;
    const int th = imax(10, (int)lroundf((float)c.h * 0.2f));
    const int tw = 2 * th;
    int tx = c.x + art->pad;
    const int ty = base - th;

    /* the word, as big as the switch is high */
    const int room = c.w - 2 * art->pad - tw - 8;
    const font_t *f = type_words_font(t->value, "Off", room, th);
    const char *word = type_cut(f, t->value, room, s_cut);
    if (art->centred) {
        tx = c.x + (c.w - tw - 8 - font_width(f, word)) / 2;
    }
    const uint32_t lit = on_its_way(t) ? ink->wait : (t->look == OWL_LOOK_STALE ? ink->dim : ink->prim);
    if (ink->mono) {
        look_chamfer(art->cv, tx, ty, tw, th, 3.0f, ink->prim, on ? 256 : 0, ink->prim, 256);
    } else if (on) {
        look_chamfer(art->cv, tx, ty, tw, th, 3.0f, lit, 60, lit, 230);
    } else {
        look_chamfer(art->cv, tx, ty, tw, th, 3.0f, ink->bg0, 120, ink->quiet, 200);
    }
    const int knob = th - 6;
    const int kx = on ? tx + tw - 3 - knob : tx + 3;
    if (ink->mono) {
        gfx_fill(art->cv, kx, ty + 3, knob, knob, on ? ink->bg0 : ink->prim, 256);
    } else if (on) {
        gfx_glow(art->cv, (float)kx + (float)knob / 2.0f, (float)ty + 3.0f + (float)knob / 2.0f, (float)knob * 1.4f, lit, 120);
        gfx_fill(art->cv, kx, ty + 3, knob, knob, ink->focus, 255);
    } else {
        gfx_fill(art->cv, kx, ty + 3, knob, knob, ink->dim, 220);
    }
    type_words(art->cv, f, tx + tw + 8, base, word, on ? number_ink(art, t) : ink->dim, al(art, 255));

    const int fy = foot_y(art, c);
    const bool has_foot = t->foot[0] != '\0' && fy - base >= 8;
    if (!on_its_way(t) && t->series_n > 0) {
        const int y0 = base + imax(4, (int)lroundf((float)c.h * 0.064f));
        const int y1 = (has_foot ? fy : c.y + c.h - art->pad / 2) - 5;
        if (y1 - y0 >= 6) {
            day_line(art, t, c.x + art->pad, y0, c.x + c.w - art->pad - 2, y1);
        }
    }
    if (has_foot) {
        foot_row(art, c, t->foot, on_its_way(t) ? ink->wait : ink->dim, on_its_way(t), NULL);
    }
}

/* text of its own: a heading in the HUD font with a hatch after it, as the top of a screen has, its note under it */
static void text_tile(const tiles_art *art, const owl_tile *t, tiles_cell c)
{
    const look_ink *ink = art->ink;
    const int width = c.w - 2 * art->pad;
    int scale = art->title;
    if (art->lone && type_micro(t->label, s_made) && micro_width(s_made, 3) <= width - 40) {
        scale = 3;
    }
    const line_set s = set_words(t->label, scale, true, width, s_made, s_cut);
    const bool note = t->foot[0] != '\0';
    const int block = 5 * s.scale + (note ? 11 : 0);
    const int y = c.y + (c.h - block) / 2;
    int x = c.x + art->pad;
    if (art->lone) {
        x = c.x + (c.w - s.w) / 2;
    }
    draw_set(art, &s, x, y, s.scale, ink->prim, 240);
    const int hy = y + s.scale;
    const int hh = 3 * s.scale;
    if (art->lone) {
        if (x - 8 - (c.x + art->pad) >= 12) {
            gfx_hatch(art->cv, c.x + art->pad, hy, x - 8 - (c.x + art->pad), hh, ink->quiet, al(art, 90));
            gfx_hatch(art->cv, x + s.w + 8, hy, c.x + c.w - art->pad - (x + s.w + 8), hh, ink->quiet, al(art, 90));
        }
    } else if (c.x + c.w - art->pad - (x + s.w + 8) >= 12) {
        gfx_hatch(art->cv, x + s.w + 8, hy, c.x + c.w - art->pad - (x + s.w + 8), hh, ink->quiet, al(art, 90));
    }
    if (note) {
        const line_set n = set_words(t->foot, 1, false, width, s_made, s_cut);
        draw_set(art, &n, art->lone ? c.x + (c.w - n.w) / 2 : x, y + 5 * s.scale + 6, 1, ink->dim, 225);
    }
}

/* the zone of the display's clock as an instrument says it: "UTC", "UTC+1", "UTC+5:30" */
static void zone_words(int32_t offset_s, char *out, int size)
{
    if (offset_s == 0) {
        snprintf(out, (size_t)size, "UTC");
        return;
    }
    const int32_t a = offset_s < 0 ? -offset_s : offset_s;
    const int hours = (int)(a / 3600);
    const int minutes = (int)(a % 3600 / 60);
    if (minutes != 0) {
        snprintf(out, (size_t)size, "UTC%c%d:%02d", offset_s < 0 ? '-' : '+', hours, minutes);
    } else {
        snprintf(out, (size_t)size, "UTC%c%d", offset_s < 0 ? '-' : '+', hours);
    }
}

/* the clock: the time on the golden line, the date at the top, its zone at the foot; alone, the time big in
 * the middle with the date under it */
static void clock_tile(const tiles_art *art, const owl_tile *t, tiles_cell c)
{
    const look_ink *ink = art->ink;
    const owl_picture *p = art->picture;
    const bool timeless = p->local_now == OWL_NO_TIME;
    words_date d;
    words_split(timeless ? 0 : p->local_now, &d);
    char time[8];
    if (timeless) {
        snprintf(time, sizeof time, "--:--");
    } else {
        snprintf(time, sizeof time, "%02d:%02d", d.hour % 24, d.minute % 60);
    }
    char date[32];
    snprintf(date, sizeof date, "%s %d %s", WORDS_DAY3[d.wday % 7], d.mday, WORDS_MONTH3[(d.month + 11) % 12]);
    char zone[16] = "";
    if (p->has_offset) {
        zone_words(p->offset_s, zone, (int)sizeof zone);
    }
    /* the link, where there is no band at the top to say it */
    const char *note = t->note;
    if (note[0] == '\0' && !art->band && p->link == OWL_LINK_OFFLINE) {
        note = timeless ? "Connecting" : "Offline";
    }
    const char *name = t->label[0] != '\0' ? t->label : (timeless ? "Time" : date);
    const char *foot = timeless ? "Waiting for the server" : (t->label[0] != '\0' ? date : zone);
    const uint32_t colour = timeless ? ink->dim : ink->focus;

    if (art->lone) {
        /* the whole screen a clock: the time as big as the glass lets it be, the date under it */
        if (t->label[0] != '\0' || note[0] != '\0') {
            title_row(art, c, t->label, note, ink->wait);
        }
        const int ds = c.h >= 160 ? 2 : 1;
        const int date_h = timeless ? 0 : 5 * ds + 10;
        const font_t *f = type_number_font(time, NULL, c.w * 9 / 10, (int)((float)c.h * 0.5f));
        const int block = type_figure_h(f) + date_h;
        const int base = c.y + (c.h - block) / 2 + type_figure_h(f);
        const int nw = type_number_w(f, time);
        type_number(art->cv, f, c.x + (c.w - nw) / 2, base, time, colour, 255);
        if (!timeless && type_micro(date, s_made)) {
            micro_text(art->cv, c.x + (c.w - micro_width(s_made, ds)) / 2, base + 10, s_made, ink->prim, al(art, 235), ds);
        }
        foot_row(art, c, timeless ? foot : zone, timeless ? ink->wait : ink->dim, timeless, NULL);
        return;
    }

    const int row = title_row(art, c, name, note, ink->wait);
    const int base = gold(c);
    const font_t *f = type_number_font(time, NULL, c.w - art->pad, base - row - number_gap(c));
    const int nw = type_number_w(f, time);
    type_number(art->cv, f, c.x + (c.w - nw) / 2, base, time, colour, 255);
    if (foot_y(art, c) - base >= 8) {
        foot_row(art, c, foot, timeless ? ink->wait : ink->dim, timeless, NULL);
    }
}

void tiles_draw(const tiles_art *art, const owl_tile *t, tiles_cell c)
{
    if (c.w < 12 || c.h < 12) {
        return;
    }
    if (t->kind != OWL_TILE_TEXT && !art->centred) {
        float open_l = 0.0f;
        float open_r = 0.0f;
        if (t->kind == OWL_TILE_GAUGE) {
            /* the ring goes through the plate's foot: the edge is left open where it does */
            const gauge_geo g = gauge_of(art, t, c);
            const float edge = (float)(c.y + c.h - 1);
            if (g.ok && g.cy + g.r + 1.0f > edge) {
                const float dy = edge - g.cy;
                const float rr = g.r + 2.5f;
                const float half = dy < rr ? sqrtf(rr * rr - dy * dy) : 0.0f;
                open_l = g.cx - half;
                open_r = g.cx + half;
            }
        }
        look_plate(art->cv, art->ink, c.x, c.y, c.w, c.h, open_l, open_r);
    }
    switch (t->kind) {
    case OWL_TILE_CLOCK:
        clock_tile(art, t, c);
        break;
    case OWL_TILE_TEXT:
        text_tile(art, t, c);
        break;
    case OWL_TILE_GAUGE:
        gauge_tile(art, t, c);
        break;
    case OWL_TILE_GRAPH:
        graph_tile(art, t, c);
        break;
    case OWL_TILE_SWITCH:
        if (t->on >= 0) {
            switch_tile(art, t, c);
        } else {
            value_tile(art, t, c);
        }
        break;
    default:
        value_tile(art, t, c);
        break;
    }
}
