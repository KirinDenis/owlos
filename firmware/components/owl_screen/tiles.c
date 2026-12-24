#include "tiles.h"

#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "letters.h"
#include "shapes.h"
#include "words.h"

/* rintf rounds a half to the even neighbour, as the server's MathF.Round does (roundf takes it away from
 * nought): 8.5 is 8 on both, and a tile's sizes come out as the server's */

const tiles_ink TILES_COLOUR = {
    .mono = false,
    .back = RGB(0x0b, 0x0d, 0x10),
    .tile = RGB(0x1b, 0x1f, 0x24),
    .text = RGB(0xe9, 0xec, 0xef),
    .muted = RGB(0x9a, 0xa1, 0xa8),
    .grid = RGB(0x34, 0x3a, 0x40),
    .series = RGB(0x33, 0x8c, 0xed),
    .band = RGB(0x33, 0x8c, 0xed),
    .band_alpha = 58,   /* the server's 0x3a of 255 */
};

const tiles_ink TILES_MONO = {
    .mono = true,
    .back = RGB(0, 0, 0),
    .tile = RGB(0, 0, 0),
    .text = RGB(255, 255, 255),
    .muted = RGB(255, 255, 255),
    .grid = RGB(255, 255, 255),
    .series = RGB(255, 255, 255),
    .band = RGB(0, 0, 0),
    .band_alpha = 0,
};

/* a rectangle in pixels' edges, as the server's SKRect */
typedef struct {
    float l;
    float t;
    float r;
    float b;
} box;

static float width_of(box b)
{
    return b.r - b.l;
}

static float height_of(box b)
{
    return b.b - b.t;
}

static float mid_x(box b)
{
    return (b.l + b.r) / 2.0f;
}

static float mid_y(box b)
{
    return (b.t + b.b) / 2.0f;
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

/* the words' face: Book, and Bold on a one-colour display, as on paper */
static letters_face words_face(const tiles_art *art)
{
    return art->ink->mono ? FACE_BOLD : FACE_BOOK;
}

static uint32_t value_ink(const tiles_art *art, const owl_tile *t)
{
    return t->look == OWL_LOOK_STALE ? art->ink->muted : art->ink->text;
}

static letters_align align_of(const tiles_art *art)
{
    return art->centred ? ALIGN_CENTRE : ALIGN_LEFT;
}

/* a disc at a point in pixels' edges: owl_gfx puts its pixels' middles on whole numbers */
static void disc(const tiles_art *art, float x, float y, float r, uint32_t c)
{
    gfx_disc(art->cv, x - 0.5f, y - 0.5f, r, c, 256);
}

/* a line one pixel high along the row at y, over the pixels whose middles are from x0 to x1 */
static void row_line(const tiles_art *art, float x0, float x1, int y, uint32_t c)
{
    gfx_hline(art->cv, (int)ceilf(x0 - 0.5f), (int)floorf(x1 - 0.5f), y, c, 256);
}

/* -- the parts every tile has ------------------------------------------------------------------------- */

/* the label at the top, cut to fit; on its right a stale value's age, or `right` (a graph's span).
 * Returns the top of the room under it */
static float label_line(const tiles_art *art, const owl_tile *t, box in, float size, const char *right)
{
    const char *note = t->note[0] != '\0' ? t->note : right;
    if (t->label[0] == '\0' && note[0] == '\0') {
        return in.t;
    }
    letters_line both;
    if (t->label[0] != '\0' && note[0] != '\0') {
        snprintf(both, LETTERS_LINE, "%s \xC2\xB7 %s", t->label, note);
    } else {
        snprintf(both, LETTERS_LINE, "%s%s", t->label, note);
    }
    const font_t *f = letters_font(words_face(art), size, both);
    const float baseline = in.t + (float)letters_cap(f);
    const float under = baseline + (float)letters_descent(f) + size * 0.15f;
    letters_line cut;
    if (art->centred) {
        letters_draw(art->cv, f, letters_cut(f, both, (int)width_of(in), cut), mid_x(in), baseline, art->ink->muted,
                     ALIGN_CENTRE);
        return under;
    }
    float note_width = note[0] != '\0' ? (float)letters_width(f, note) + size * 0.6f : 0.0f;
    if (note_width > width_of(in) * 0.5f) {
        note = "";
        note_width = 0.0f;
    }
    letters_draw(art->cv, f, letters_cut(f, t->label, (int)(width_of(in) - note_width), cut), in.l, baseline,
                 art->ink->muted, ALIGN_LEFT);
    letters_draw(art->cv, f, note, in.r, baseline, art->ink->muted, ALIGN_RIGHT);
    return under;
}

/* a line of quiet words at the tile's foot */
static void foot_line(const tiles_art *art, const char *words, box in, float size)
{
    const font_t *f = letters_font(words_face(art), size, words);
    letters_line cut;
    letters_draw(art->cv, f, letters_cut(f, words, (int)width_of(in), cut), art->centred ? mid_x(in) : in.l,
                 in.b - (float)letters_descent(f), art->ink->muted, align_of(art));
}

/* quiet words right under the label: why a tile shows nothing */
static void why(const tiles_art *art, const char *words, box in, float size, float top)
{
    const font_t *f = letters_font(words_face(art), size, words);
    const float step = size * 1.3f;
    int most = (int)((in.b - top - size * 0.3f) / step);
    if (most < 1) {
        most = 1;
    }
    if (most > 4) {
        most = 4;
    }
    letters_line lines[4];
    int n = letters_wrap(f, words, (int)width_of(in), lines, most);
    float baseline = top + size * 0.3f + (float)letters_cap(f);
    for (int i = 0; i < n; i++) {
        letters_draw(art->cv, f, lines[i], art->centred ? mid_x(in) : in.l, baseline, art->ink->muted, align_of(art));
        baseline += step;
    }
}

/* a text the server reads as a number: "21.5", "1,013", "-3" */
static bool is_number(const char *text)
{
    char plain[48];
    int n = 0;
    for (const char *s = text; *s != '\0' && n < (int)sizeof plain - 1; s++) {
        if (*s != ',') {
            plain[n++] = *s;
        }
    }
    plain[n] = '\0';
    if (n == 0) {
        return false;
    }
    char *end = NULL;
    strtod(plain, &end);
    if (end == plain) {
        return false;
    }
    while (*end == ' ') {
        end++;
    }
    return *end == '\0';
}

/* the value and its unit side by side: how wide, with the gap the server leaves between them */
static float value_width(const font_t *big, const font_t *small, const char *value, const char *unit)
{
    float w = (float)letters_width(big, value);
    if (unit[0] != '\0') {
        w += letters_em(big) * 0.12f + (float)letters_width(small, unit);
    }
    return w;
}

/* the value big - a number with its unit after it at half the size, or words a little smaller - as large
 * as the room. Returns its baseline */
static float big_value(const tiles_art *art, const owl_tile *t, float left, float top, float width, float height)
{
    const bool number = t->unit[0] != '\0' || is_number(t->value);
    float size = height / 0.74f;
    if (!number) {
        size *= 0.72f;
    }
    float wide = 100.0f * letters_per_em(FACE_BOLD, t->value);
    if (t->unit[0] != '\0') {
        wide += 12.0f + 50.0f * letters_per_em(words_face(art), t->unit);
    }
    if (wide > 0.0f) {
        size = fminf(size, width / wide * 100.0f);
    }
    size = floorf(fmaxf(size, 8.0f));

    /* the baked size: the biggest up to it with which the value and its unit fit */
    const font_t *big = letters_font(FACE_BOLD, size, t->value);
    const font_t *small = letters_font(words_face(art), rintf(letters_em(big) * 0.5f), t->unit);
    while (value_width(big, small, t->value, t->unit) > width) {
        const font_t *less = letters_smaller(FACE_BOLD, big, t->value);
        if (less == big) {
            break;
        }
        big = less;
        small = letters_font(words_face(art), rintf(letters_em(big) * 0.5f), t->unit);
    }

    const float baseline = top + (float)letters_cap(big);
    letters_line cut;
    const char *value = letters_cut(big, t->value, (int)width, cut);
    const bool unit = t->unit[0] != '\0' && value == t->value;
    float x = left;
    if (art->centred) {
        x = left + (width - value_width(big, small, value, unit ? t->unit : "")) / 2.0f;
    }
    letters_draw(art->cv, big, value, x, baseline, value_ink(art, t), ALIGN_LEFT);
    if (unit) {
        letters_draw(art->cv, small, t->unit, x + (float)letters_width(big, value) + letters_em(big) * 0.12f, baseline,
                     art->ink->muted, ALIGN_LEFT);
    }
    return baseline;
}

/* -- the history -------------------------------------------------------------------------------------- */

/* the points of one run of a history in pixels, for the shapes: one drawing at a time uses them */
static float s_x[OWL_SERIES_MAX];
static float s_top[OWL_SERIES_MAX];
static float s_bottom[OWL_SERIES_MAX];

/* the length of one step: the shortest time between two points (a series has a point a step at most) */
static float series_step(const owl_point *p, int n, float span)
{
    float step = 0.0f;
    for (int i = 1; i < n; i++) {
        float d = (float)(p[i].at - p[i - 1].at);
        if (d > 0.0f && (step == 0.0f || d < step)) {
            step = d;
        }
    }
    return step > 0.0f ? step : span / 96.0f;
}

typedef struct {
    box b;
    float span;
    double lo;
    double hi;
} plot_map;

static float plot_x(const plot_map *m, float at)
{
    return m->b.l + clampf(at / m->span, 0.0f, 1.0f) * width_of(m->b);
}

static float plot_y(const plot_map *m, double v)
{
    return m->b.b - clampf((float)((v - m->lo) / (m->hi - m->lo)), 0.0f, 1.0f) * height_of(m->b);
}

/* a bool's history: a column for each step, as high as the share of it the bool was true */
static void columns(const tiles_art *art, const owl_point *p, int n, const plot_map *m, float step)
{
    row_line(art, m->b.l, m->b.r, (int)rintf(m->b.b) - 1, art->ink->grid);
    for (int i = 0; i < n; i++) {
        if (p[i].avg <= 0.0f) {
            continue;
        }
        float left = rintf(plot_x(m, (float)p[i].at - step / 2.0f));
        float right = rintf(plot_x(m, (float)p[i].at + step / 2.0f));
        if (right - left >= 3.0f) {
            right -= 1.0f;
        }
        right = fmaxf(right, left + 1.0f);
        const float top = rintf(plot_y(m, p[i].avg));
        const float bottom = rintf(m->b.b);
        gfx_fill(art->cv, (int)left, (int)top, (int)(right - left), (int)(bottom - top), art->ink->series, 256);
    }
}

/* the steps in the box between lo and hi: a number as the line of their averages over the band of their
 * lowest to highest, a gap where there were no readings; a bool as columns of the share it was on */
static void plot_series(const tiles_art *art, const owl_tile *t, box b, double lo, double hi, bool mark_last)
{
    int n = t->series_n < OWL_SERIES_MAX ? (int)t->series_n : OWL_SERIES_MAX;
    const float span = (float)t->span_s;
    if (span <= 0.0f || n == 0) {
        return;
    }
    const owl_point *p = t->series;
    const float step = series_step(p, n, span);
    const plot_map m = { b, span, lo, hi > lo ? hi : lo + 1.0 };
    if (t->is_bool) {
        columns(art, p, n, &m, step);
        return;
    }
    const float stroke = art->ink->mono ? 1.0f : clampf(height_of(b) / 22.0f, 1.25f, 2.5f);
    const uint32_t line = t->look == OWL_LOOK_STALE ? art->ink->muted : art->ink->series;
    int start = 0;
    for (int i = 1; i <= n; i++) {
        if (i < n && (float)(p[i].at - p[i - 1].at) <= step * 1.6f) {
            continue;
        }
        /* a run, from start to i: no gap in it longer than 1.6 steps */
        const int count = i - start;
        if (count == 1) {
            /* a lone step: a short stroke the width of its step */
            const float half = fmaxf(stroke, step / span * width_of(b) / 2.0f);
            const float x = plot_x(&m, (float)p[start].at);
            const float y = plot_y(&m, p[start].avg);
            s_x[0] = x - half;
            s_x[1] = x + half;
            s_top[0] = y;
            s_top[1] = y;
            shape_trace(art->cv, s_x, s_top, 2, stroke, line, 256);
        } else {
            for (int k = 0; k < count; k++) {
                s_x[k] = plot_x(&m, (float)p[start + k].at);
                s_top[k] = plot_y(&m, p[start + k].max);
                s_bottom[k] = plot_y(&m, p[start + k].min);
            }
            if (!art->ink->mono) {
                shape_band(art->cv, s_x, s_top, s_bottom, count, art->ink->band, art->ink->band_alpha);
            }
            for (int k = 0; k < count; k++) {
                s_top[k] = plot_y(&m, p[start + k].avg);
            }
            shape_trace(art->cv, s_x, s_top, count, stroke, line, 256);
        }
        start = i;
    }
    if (mark_last) {
        const owl_point *last = &p[n - 1];
        disc(art, plot_x(&m, (float)last->at), plot_y(&m, last->avg), art->ink->mono ? 1.5f : stroke * 1.7f, line);
    }
}

/* the history small, between its own lowest and highest, the last point marked */
static void spark(const tiles_art *art, const owl_tile *t, box b)
{
    if (t->series_n == 0) {
        return;
    }
    if (t->is_bool) {
        plot_series(art, t, b, 0.0, 1.0, true);
        return;
    }
    double lo = t->series[0].min;
    double hi = t->series[0].max;
    for (int i = 1; i < (int)t->series_n && i < OWL_SERIES_MAX; i++) {
        lo = fmin(lo, (double)t->series[i].min);
        hi = fmax(hi, (double)t->series[i].max);
    }
    if (hi - lo < 1e-9) {
        lo -= 0.5;
        hi += 0.5;
    }
    plot_series(art, t, b, lo, hi, true);
}

/* -- the kinds ---------------------------------------------------------------------------------------- */

/* a value: the number or the words big, the day under it, the day's range in words at the foot */
static void value_tile(const tiles_art *art, const owl_tile *t, box in, float size)
{
    const float top = label_line(art, t, in, size, "");
    if (t->look == OWL_LOOK_MISSING) {
        why(art, t->foot, in, size, top);
        return;
    }
    const float room = in.b - top;
    const bool foot = t->foot[0] != '\0' && room >= size * 4.4f;
    const float foot_height = foot ? size * 1.35f : 0.0f;
    const bool day = t->series_n > 0 && room - foot_height >= size * 2.8f;
    const float value_height = (room - foot_height) * (day ? 0.5f : 0.9f);
    const float baseline = big_value(art, t, in.l, top + size * 0.2f, width_of(in), value_height);
    if (day) {
        box b = { in.l, baseline + size * 0.45f, in.r, in.b - foot_height - (foot ? size * 0.25f : 0.0f) };
        if (height_of(b) >= 6.0f) {
            spark(art, t, b);
        }
    }
    if (foot) {
        foot_line(art, t->foot, in, size);
    }
}

/* a switch: its state as a switch drawn on or off and its word, the day under it, the share of it on */
static void switch_tile(const tiles_art *art, const owl_tile *t, box in, float size)
{
    const float top = label_line(art, t, in, size, "");
    if (t->look == OWL_LOOK_MISSING) {
        why(art, t->foot, in, size, top);
        return;
    }
    const float room = in.b - top;
    const bool foot = t->foot[0] != '\0' && room >= size * 4.2f;
    const float foot_height = foot ? size * 1.5f : 0.0f;
    const bool day = t->series_n > 0 && room - foot_height >= size * 3.6f;
    const float row = fminf((room - foot_height) * (day ? 0.5f : 0.85f), size * 2.6f);
    const float pill = fmaxf(8.0f, rintf(row * 0.8f));
    const float y = rintf(top + size * 0.25f);
    const font_t *word = letters_font(FACE_BOLD, rintf(pill * 0.95f), t->value);
    const float track_width = rintf(pill * 1.75f);
    float left = in.l;
    if (art->centred) {
        left = rintf(mid_x(in) - (track_width + pill * 0.45f + (float)letters_width(word, t->value)) / 2.0f);
    }
    const box track = { left, y, left + track_width, y + pill };
    const bool on = t->on == 1;
    const bool stale = t->look == OWL_LOOK_STALE;
    uint32_t knob;
    if (art->ink->mono) {
        shape_round_rect(art->cv, track.l, track.t, track.r, track.b, pill / 2.0f, art->ink->text, 256);
        if (!on) {
            /* off: the track's outline alone */
            shape_round_rect(art->cv, track.l + 1.0f, track.t + 1.0f, track.r - 1.0f, track.b - 1.0f, pill / 2.0f - 1.0f,
                             art->ink->back, 256);
        }
        knob = on ? art->ink->back : art->ink->text;
    } else {
        const uint32_t fill = on ? (stale ? art->ink->muted : art->ink->series) : art->ink->grid;
        shape_round_rect(art->cv, track.l, track.t, track.r, track.b, pill / 2.0f, fill, 256);
        knob = on ? art->ink->text : art->ink->muted;
    }
    disc(art, on ? track.r - pill / 2.0f : track.l + pill / 2.0f, mid_y(track), pill * 0.36f, knob);

    const float word_x = track.r + pill * 0.45f;
    letters_line cut;
    letters_draw(art->cv, word, letters_cut(word, t->value, (int)(in.r - word_x), cut), word_x,
                 mid_y(track) + (float)letters_cap(word) / 2.0f, value_ink(art, t), ALIGN_LEFT);
    if (day) {
        box b = { in.l, track.b + size * 0.6f, in.r, in.b - foot_height - (foot ? size * 0.25f : 0.0f) };
        if (height_of(b) >= 4.0f) {
            spark(art, t, b);
        }
    }
    if (foot) {
        foot_line(art, t->foot, in, size);
    }
}

/* a gauge: a half circle from its lowest end to its highest, filled up to the value; the value in it, the
 * ends under it */
static void gauge_tile(const tiles_art *art, const owl_tile *t, box in, float size)
{
    const float top = label_line(art, t, in, size, "");
    if (t->look == OWL_LOOK_MISSING) {
        why(art, t->foot, in, size, top);
        return;
    }
    const float end_size = fmaxf(8.0f, rintf(size * 0.9f));
    const float room = in.b - top - end_size * 1.5f;
    const float radius = fminf(width_of(in) / 2.16f, room / 1.08f);
    if (radius < 10.0f || !t->has_number) {
        big_value(art, t, in.l, top + size * 0.2f, width_of(in), (in.b - top) * 0.8f);
        return;
    }
    const float stroke = art->ink->mono ? fmaxf(2.0f, rintf(radius * 0.16f)) : radius * 0.16f;
    const float block = radius * 1.08f + end_size * 1.5f;
    const float cx = mid_x(in);
    const float cy = top + (in.b - top - block) / 2.0f + radius * 1.08f;
    const float span = t->max - t->min;
    const float share = span > 0.0f ? clampf((t->number - t->min) / span, 0.0f, 1.0f) : 0.0f;
    if (art->ink->mono) {
        shape_arc(art->cv, cx, cy, radius, 1.0f, -90.0f, 90.0f, art->ink->text, 256);
    } else {
        shape_arc(art->cv, cx, cy, radius, stroke, -90.0f, 90.0f, art->ink->grid, 256);
    }
    if (share > 0.0f) {
        const uint32_t fill = t->look == OWL_LOOK_STALE ? art->ink->muted : art->ink->series;
        shape_arc(art->cv, cx, cy, radius, stroke, -90.0f, -90.0f + 180.0f * share, fill, 256);
    }

    /* the value inside the arc, over its middle, smaller until it fits */
    const font_t *big = letters_font(FACE_BOLD, floorf(radius * 0.46f / 0.74f), t->value);
    const font_t *small = letters_font(words_face(art), rintf(letters_em(big) * 0.5f), t->unit);
    while (value_width(big, small, t->value, t->unit) > radius * 1.4f) {
        const font_t *less = letters_smaller(FACE_BOLD, big, t->value);
        if (less == big) {
            break;
        }
        big = less;
        small = letters_font(words_face(art), rintf(letters_em(big) * 0.5f), t->unit);
    }
    const float x = cx - value_width(big, small, t->value, t->unit) / 2.0f;
    const float baseline = cy - radius * 0.075f;
    letters_draw(art->cv, big, t->value, x, baseline, value_ink(art, t), ALIGN_LEFT);
    if (t->unit[0] != '\0') {
        letters_draw(art->cv, small, t->unit, x + (float)letters_width(big, t->value) + letters_em(big) * 0.12f, baseline,
                     art->ink->muted, ALIGN_LEFT);
    }

    char lo[24];
    char hi[24];
    words_number(t->min, t->unit_code, lo, (int)sizeof lo);
    words_number(t->max, t->unit_code, hi, (int)sizeof hi);
    const font_t *end = letters_font(words_face(art), end_size, "-0123456789.,");
    const float end_baseline = cy + end_size * 1.3f;
    letters_draw(art->cv, end, lo, cx - radius, end_baseline, art->ink->muted, ALIGN_CENTRE);
    letters_draw(art->cv, end, hi, cx + radius, end_baseline, art->ink->muted, ALIGN_CENTRE);
}

/* a graph: the value over its span with its axes, numbers on the left, times along the bottom when there
 * is room */
static void graph_tile(const tiles_art *art, const owl_tile *t, box in, float size)
{
    const float top = label_line(art, t, in, size, t->span);
    if (t->look == OWL_LOOK_MISSING) {
        why(art, t->foot, in, size, top);
        return;
    }
    const box area = { in.l, top + size * 0.2f, in.r, in.b };
    const float tick_size = fmaxf(8.0f, rintf(size * 0.85f));
    const font_t *tick = letters_font(words_face(art), tick_size, NULL);
    const float cap = (float)letters_cap(tick);
    letters_line cut;
    if (t->series_n == 0) {
        letters_draw(art->cv, tick, letters_cut(tick, "No readings in this span.", (int)width_of(area), cut), mid_x(area),
                     mid_y(area) + cap / 2.0f, art->ink->muted, ALIGN_CENTRE);
        return;
    }

    int about = (int)(height_of(area) / (tick_size * 2.8f));
    about = about < 2 ? 2 : (about > 5 ? 5 : about);
    double marks[16];
    char words[16][24];
    int n;
    if (t->is_bool) {
        n = about >= 3 ? 3 : 2;
        for (int i = 0; i < n; i++) {
            marks[i] = (double)i / (double)(n - 1);
            snprintf(words[i], sizeof words[i], "%d %%", (int)lrint(marks[i] * 100.0));
        }
    } else {
        double lo = t->series[0].min;
        double hi = t->series[0].max;
        for (int i = 1; i < (int)t->series_n && i < OWL_SERIES_MAX; i++) {
            lo = fmin(lo, (double)t->series[i].min);
            hi = fmax(hi, (double)t->series[i].max);
        }
        n = words_ticks(lo, hi, about, marks, 16);
        const int decimals = n > 1 ? words_tick_decimals(marks[1] - marks[0]) : 0;
        for (int i = 0; i < n; i++) {
            char number[20];
            words_fixed(marks[i], decimals, number, (int)sizeof number);
            if (t->unit[0] != '\0') {
                snprintf(words[i], sizeof words[i], "%s %s", number, t->unit);
            } else {
                snprintf(words[i], sizeof words[i], "%s", number);
            }
        }
    }
    if (n < 1) {
        return;
    }
    const double lo = marks[0];
    const double hi = marks[n - 1] > lo ? marks[n - 1] : lo + 1.0;
    const bool times = height_of(area) >= tick_size * 5.5f;
    float numbers_width = 0.0f;
    for (int i = 0; i < n; i++) {
        numbers_width = fmaxf(numbers_width, (float)letters_width(tick, words[i]));
    }
    const box plot = { area.l + numbers_width + tick_size * 0.5f, area.t + cap / 2.0f + 1.0f, area.r - 1.0f,
                       area.b - (times ? tick_size * 1.7f : cap / 2.0f + 1.0f) };
    if (width_of(plot) < 12.0f || height_of(plot) < 8.0f) {
        spark(art, t, area);
        return;
    }
    for (int i = 0; i < n; i++) {
        const float y = rintf(plot.b - (float)((marks[i] - lo) / (hi - lo)) * height_of(plot));
        if (!art->ink->mono || i == 0) {
            row_line(art, plot.l, plot.r, (int)y, art->ink->grid);
        }
        letters_draw(art->cv, tick, words[i], plot.l - tick_size * 0.4f, y + 0.5f + cap / 2.0f, art->ink->muted,
                     ALIGN_RIGHT);
    }
    if (times) {
        int about_x = (int)(width_of(plot) / (tick_size * 6.0f));
        about_x = about_x < 2 ? 2 : (about_x > 6 ? 6 : about_x);
        const int64_t to = art->picture->local_now;
        const int64_t from = to - t->span_s;
        words_time marks_x[16];
        const int count = words_times(from, to, about_x, marks_x, 16);
        for (int i = 0; i < count; i++) {
            const float share = (float)(marks_x[i].at - from) / (float)t->span_s;
            if (share < 0.04f || share > 0.96f) {
                continue;
            }
            letters_draw(art->cv, tick, marks_x[i].words, plot.l + share * width_of(plot), plot.b + tick_size * 1.35f,
                         art->ink->muted, ALIGN_CENTRE);
        }
    }
    plot_series(art, t, plot, lo, hi, false);
}

/* text of its own: the title as large as fits, and a quiet note under it */
static void text_tile(const tiles_art *art, const owl_tile *t, box in, float size)
{
    const bool foot = t->foot[0] != '\0';
    const float foot_room = foot ? size * 1.7f : 0.0f;
    float big = fminf((height_of(in) - foot_room) * 0.42f / 0.74f, 48.0f);
    big = floorf(fmaxf(8.0f, fminf(big, letters_fit(FACE_BOLD, t->label, width_of(in), big))));
    const font_t *f = letters_font_within(FACE_BOLD, big, t->label, (int)width_of(in));
    const float block = (float)letters_cap(f) + foot_room;
    const float baseline = in.t + (height_of(in) - block) / 2.0f + (float)letters_cap(f);
    const float x = art->alone ? mid_x(in) : in.l;
    const letters_align align = art->alone ? ALIGN_CENTRE : ALIGN_LEFT;
    letters_line cut;
    letters_draw(art->cv, f, letters_cut(f, t->label, (int)width_of(in), cut), x, baseline, art->ink->text, align);
    if (foot) {
        const font_t *note = letters_font(words_face(art), size, t->foot);
        letters_draw(art->cv, note, letters_cut(note, t->foot, (int)width_of(in), cut), x, baseline + size * 1.7f,
                     art->ink->muted, align);
    }
}

/* the clock: the time big, the date under it, at the display's own time; centred when it is the whole screen */
static void clock_tile(const tiles_art *art, const owl_tile *t, box in, float size)
{
    words_date d;
    words_split(art->picture->local_now, &d);
    char time[8];
    snprintf(time, sizeof time, "%02d:%02d", d.hour % 24, d.minute % 60);
    const float under = label_line(art, t, in, size, "");
    /* a note alone, with no label, stands in the corner and the time keeps its place */
    const float top = t->label[0] != '\0' ? under : in.t;
    const float room = in.b - top;
    float big = fminf(room * 0.6f / 0.74f, letters_fit(FACE_BOLD, time, width_of(in) * (art->alone ? 0.86f : 1.0f), 400.0f));
    big = floorf(fmaxf(8.0f, big));
    const font_t *f = letters_font_within(FACE_BOLD, big, time, (int)width_of(in));
    const float date_size = clampf(fmaxf(rintf(letters_em(f) * 0.2f), art->alone ? 8.0f : size), 8.0f, 40.0f);
    char date[48];
    snprintf(date, sizeof date, "%s %d %s", WORDS_DAY[d.wday], d.mday, WORDS_MONTH[d.month - 1]);
    const font_t *df = letters_font(words_face(art), date_size, date);
    if ((float)letters_width(df, date) > width_of(in)) {
        snprintf(date, sizeof date, "%s %d %s", WORDS_DAY3[d.wday], d.mday, WORDS_MONTH3[d.month - 1]);
    }
    const float cap = (float)letters_cap(f);
    const bool dated = (float)letters_width(df, date) <= width_of(in) && room >= cap + date_size * 2.0f;
    const float gap = letters_em(f) * 0.3f;
    const float block = cap + (dated ? gap + (float)letters_cap(df) : 0.0f);
    const float baseline = top + (room - block) / 2.0f + cap;
    const float x = art->alone ? mid_x(in) : in.l;
    const letters_align align = art->alone ? ALIGN_CENTRE : ALIGN_LEFT;
    letters_draw(art->cv, f, time, x, baseline, art->ink->text, align);
    if (dated) {
        letters_draw(art->cv, df, date, x, baseline + gap + (float)letters_cap(df), art->ink->muted, align);
    }
}

void tiles_draw(const tiles_art *art, const owl_tile *t, float x0, float y0, float x1, float y1)
{
    const bool surface = !art->ink->mono && t->kind != OWL_TILE_TEXT && !art->centred;
    if (surface) {
        shape_round_rect(art->cv, x0, y0, x1, y1, art->radius, art->ink->tile, 256);
    }
    const box in = { x0 + art->pad, y0 + art->pad, x1 - art->pad, y1 - art->pad };
    if (width_of(in) < 4.0f || height_of(in) < 4.0f) {
        return;
    }
    const float size = art->label;
    switch (t->kind) {
    case OWL_TILE_CLOCK:
        clock_tile(art, t, in, size);
        break;
    case OWL_TILE_TEXT:
        text_tile(art, t, in, size);
        break;
    case OWL_TILE_GAUGE:
        gauge_tile(art, t, in, size);
        break;
    case OWL_TILE_GRAPH:
        graph_tile(art, t, in, size);
        break;
    case OWL_TILE_SWITCH:
        if (t->on >= 0) {
            switch_tile(art, t, in, size);
        } else {
            value_tile(art, t, in, size);
        }
        break;
    default:
        value_tile(art, t, in, size);
        break;
    }
}
