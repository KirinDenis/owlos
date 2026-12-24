#include "type.h"

#include <string.h>

/* -- MICRO ---------------------------------------------------------------------------------------------- */

/* the signs MICRO has besides the figures and the letters (owl_gfx/font.c) */
static const char MICRO_SIGNS[] = "+-:%./*<>=()!?,'[]_#~|^";

static bool micro_has(uint32_t c)
{
    if ((c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == ' ') {
        return true;
    }
    return c < 128 && c != 0 && strchr(MICRO_SIGNS, (int)c) != NULL;
}

/* a letter MICRO lacks, as the one it writes for it: 0 when there is none */
static char micro_for(uint32_t c)
{
    switch (c) {
    case 0x00B0:            /* the degree: MICRO's '*' is drawn as one */
        return '*';
    case 0x00B7:            /* the middle dot between a place and its device */
    case 0x2013:
    case 0x2014:
    case 0x2212:
        return '-';
    case 0x2018:
    case 0x2019:
    case 0x201C:
    case 0x201D:
    case '"':
        return '\'';
    case ';':
        return ',';
    case 0x00B2:
        return '2';
    case 0x00B3:
        return '3';
    case 0x00B5:            /* micro, as in µg/m³: "UG/M3", as instruments write it */
        return 'U';
    case 0x00D7:
        return 'X';
    default:
        return 0;
    }
}

bool type_micro(const char *utf8, type_line out)
{
    int n = 0;
    const char *s = utf8;
    while (*s != '\0') {
        const uint32_t c = utf8_next(&s);
        char m = micro_has(c) ? (char)c : micro_for(c);
        if (c == 0x2026) {
            if (n + 3 >= TYPE_LINE) {
                break;
            }
            out[n++] = '.';
            out[n++] = '.';
            out[n++] = '.';
            continue;
        }
        if (m == 0) {
            out[0] = '\0';
            return false;
        }
        if (n + 1 >= TYPE_LINE) {
            break;
        }
        out[n++] = m;
    }
    out[n] = '\0';
    return true;
}

/* how many letters of MICRO fit in width at scale */
static int micro_fits(int width, int scale)
{
    const int n = (width / scale + 1) / MICRO_ADV;
    return n > 0 ? n : 0;
}

const char *type_micro_cut(const char *micro, int scale, int width, type_line out)
{
    if (micro_width(micro, scale) <= width) {
        return micro;
    }
    int keep = micro_fits(width, scale) - 3;
    if (keep < 0) {
        keep = 0;
    }
    const int len = (int)strlen(micro);
    if (keep > len) {
        keep = len;
    }
    while (keep > 0 && micro[keep - 1] == ' ') {
        keep--;
    }
    memcpy(out, micro, (size_t)keep);
    memcpy(out + keep, "...", 4);
    return out;
}

int type_micro_wrap(const char *micro, int scale, int width, type_line *lines, int most)
{
    const int room = micro_fits(width, scale) < TYPE_LINE - 1 ? micro_fits(width, scale) : TYPE_LINE - 1;
    int n = 0;
    const char *s = micro;
    while (*s == ' ') {
        s++;
    }
    while (*s != '\0' && n < most && room > 0) {
        int len = (int)strlen(s);
        int take = len;
        if (len > room) {
            /* break at the last space that leaves the line in its room, or in a word longer than a line */
            take = room;
            for (int i = room; i > 0; i--) {
                if (s[i] == ' ') {
                    take = i;
                    break;
                }
            }
        }
        if (n == most - 1 && take < len) {
            /* the last line there is room for: what is left, cut */
            type_line rest;
            memcpy(rest, s, (size_t)(len < TYPE_LINE - 1 ? len : TYPE_LINE - 1));
            rest[len < TYPE_LINE - 1 ? len : TYPE_LINE - 1] = '\0';
            type_line cut;
            const char *c = type_micro_cut(rest, scale, width, cut);
            strcpy(lines[n++], c);
            break;
        }
        memcpy(lines[n], s, (size_t)take);
        lines[n][take] = '\0';
        while (take > 0 && lines[n][take - 1] == ' ') {
            lines[n][--take] = '\0';
        }
        n++;
        s += take;
        while (*s == ' ') {
            s++;
        }
    }
    return n;
}

void type_no_stop(type_line words)
{
    int n = (int)strlen(words);
    while (n > 0 && words[n - 1] == ' ') {
        words[--n] = '\0';
    }
    if (n > 1 && words[n - 1] == '.' && words[n - 2] != '.') {
        words[--n] = '\0';
    }
}

/* -- Cascadia ------------------------------------------------------------------------------------------- */

static const glyph_t *glyph_of(const font_t *f, uint32_t cp)
{
    int lo = 0;
    int hi = (int)f->count - 1;
    while (lo <= hi) {
        const int m = (lo + hi) / 2;
        if (f->glyphs[m].cp == cp) {
            return &f->glyphs[m];
        }
        if (f->glyphs[m].cp < cp) {
            lo = m + 1;
        } else {
            hi = m - 1;
        }
    }
    return NULL;
}

bool type_holds(const font_t *f, const char *utf8)
{
    const char *s = utf8;
    while (*s != '\0') {
        if (glyph_of(f, utf8_next(&s)) == NULL) {
            return false;
        }
    }
    return true;
}

const char *type_cut(const font_t *f, const char *utf8, int width, type_line out)
{
    if (font_width(f, utf8) <= width) {
        return utf8;
    }
    const int dots = font_width(f, "...");
    int n = 0;
    const char *s = utf8;
    out[0] = '\0';
    while (*s != '\0') {
        const char *from = s;
        utf8_next(&s);
        const int len = (int)(s - from);
        if (n + len + 4 > TYPE_LINE) {
            break;
        }
        memcpy(out + n, from, (size_t)len);
        out[n + len] = '\0';
        if (font_width(f, out) + dots > width) {
            out[n] = '\0';
            break;
        }
        n += len;
    }
    while (n > 0 && out[n - 1] == ' ') {
        out[--n] = '\0';
    }
    memcpy(out + n, "...", 4);
    return out;
}

int type_figure_h(const font_t *f)
{
    const glyph_t *g = glyph_of(f, '0');
    return g != NULL ? g->h : f->ascent;
}

int type_figure_w(const font_t *f)
{
    const glyph_t *g = glyph_of(f, '0');
    return g != NULL ? g->adv : f->line_h / 2;
}

int type_cap_h(const font_t *f)
{
    const glyph_t *g = glyph_of(f, 'H');
    if (g == NULL) {
        g = glyph_of(f, '0');
    }
    return g != NULL ? g->h : f->ascent * 7 / 10;
}

bool type_is_number(const char *s)
{
    bool figure = false;
    for (; *s != '\0'; s++) {
        if (*s >= '0' && *s <= '9') {
            figure = true;
        } else if (strchr(".,:-+", *s) == NULL) {
            return false;
        }
    }
    return figure;
}

/* the room a sign of a number takes, of a figure's advance */
static int sign_w(const font_t *f, char ch)
{
    const int adv = type_figure_w(f);
    if (ch == '.' || ch == ':') {
        return adv / 2;
    }
    if (ch == ',') {
        return adv / 3;
    }
    return adv;
}

int type_number_w(const font_t *f, const char *s)
{
    int w = 0;
    for (; *s != '\0'; s++) {
        w += sign_w(f, *s);
    }
    return w;
}

int type_number(canvas_t *cv, const font_t *f, int x, int base, const char *s, uint32_t c, int a)
{
    const int adv = type_figure_w(f);
    const int half = adv / 2;
    const int top = base - f->ascent;
    char one[2] = { 0, 0 };
    int pen = x;
    for (; *s != '\0'; s++) {
        one[0] = *s;
        if (*s == ',') {
            /* the thousands: a thin space, as an instrument writes 1 013 */
        } else if (*s == '.') {
            font_text(cv, f, pen - (adv - half) / 2, top, one, c, a);
        } else if (*s == ':') {
            if (glyph_of(f, ':') != NULL) {
                font_text(cv, f, pen - (adv - half) / 2, top, one, c, a);
            } else {
                /* a face with no colon: its point twice, the upper one as high as a colon's */
                const glyph_t *dot = glyph_of(f, '.');
                const int rise = dot != NULL ? (type_figure_h(f) * 77 + 50) / 100 - dot->h : 0;
                font_text(cv, f, pen - (adv - half) / 2, top, ".", c, a);
                font_text(cv, f, pen - (adv - half) / 2, top - rise, ".", c, a);
            }
        } else {
            font_text(cv, f, pen, top, one, c, a);
        }
        pen += sign_w(f, *s);
    }
    return pen - x;
}

/* the number fonts, biggest first */
static const font_t *const NUMBER_FONTS[] = { &FONT_TEMP, &FONT_HUGE, &FONT_HUD, &FONT_BIG, &FONT_VAL, &FONT_LABEL,
                                              &FONT_MEDIUM };
#define NUMBER_FONT_N ((int)(sizeof NUMBER_FONTS / sizeof NUMBER_FONTS[0]))

/* every sign of the number is the font's, or is drawn without it (the comma a gap, the colon two points) */
static bool holds_number(const font_t *f, const char *s)
{
    char one[2] = { 0, 0 };
    for (; *s != '\0'; s++) {
        if (*s == ',' || *s == ':') {
            continue;
        }
        one[0] = *s;
        if (!type_holds(f, one)) {
            return false;
        }
    }
    return true;
}

const font_t *type_number_font(const char *s, const char *least, int width, int height)
{
    for (int i = 0; i < NUMBER_FONT_N; i++) {
        const font_t *f = NUMBER_FONTS[i];
        const bool room = type_number_w(f, s) <= width && (least == NULL || type_number_w(f, least) <= width);
        if (type_figure_h(f) <= height && room && holds_number(f, s)) {
            return f;
        }
    }
    return NUMBER_FONTS[NUMBER_FONT_N - 1];
}

const font_t *type_number_font_round(const char *s, const char *least, float r)
{
    for (int i = 0; i < NUMBER_FONT_N; i++) {
        const font_t *f = NUMBER_FONTS[i];
        int w = type_number_w(f, s);
        if (least != NULL && type_number_w(f, least) > w) {
            w = type_number_w(f, least);
        }
        const float hw = (float)(w - 4) / 2.0f;
        const float hh = (float)type_figure_h(f) / 2.0f;
        if (hw * hw + hh * hh <= r * r && holds_number(f, s)) {
            return f;
        }
    }
    return NUMBER_FONTS[NUMBER_FONT_N - 1];
}

static const font_t *const WORD_FONTS[] = { &FONT_VAL, &FONT_LABEL, &FONT_MEDIUM, &FONT_SMALL };
#define WORD_FONT_N ((int)(sizeof WORD_FONTS / sizeof WORD_FONTS[0]))

const font_t *type_words_font(const char *utf8, const char *least, int width, int height)
{
    const font_t *smallest = NULL;
    for (int i = 0; i < WORD_FONT_N; i++) {
        const font_t *f = WORD_FONTS[i];
        if (!type_holds(f, utf8)) {
            continue;
        }
        smallest = f;
        const bool room = font_width(f, utf8) <= width && (least == NULL || font_width(f, least) <= width);
        if (type_cap_h(f) <= height && room) {
            return f;
        }
    }
    return smallest != NULL ? smallest : &FONT_SMALL;
}

const font_t *type_unit_font(const font_t *number)
{
    if (number == &FONT_TEMP) {
        return &FONT_VAL;
    }
    if (number == &FONT_HUGE) {
        return &FONT_LABEL;
    }
    if (number == &FONT_HUD || number == &FONT_BIG) {
        return &FONT_MEDIUM;
    }
    return &FONT_SMALL;
}

void type_words(canvas_t *cv, const font_t *f, int x, int base, const char *utf8, uint32_t c, int a)
{
    font_text(cv, f, x, base - f->ascent, utf8, c, a);
}
