#include "letters.h"

#include <math.h>
#include <stdio.h>
#include <string.h>

/* one baked size of a face, with its em: the number in its name */
typedef struct {
    const font_t *font;
    float em;
} rung;

/* each face's sizes, smallest first: the words at every size a tile's small words come in, so a label takes
 * the room it takes on the server; a value a step of about a tenth from the size the server draws it at */
static const rung BOOK[] = {
    { &FONT_BOOK_8, 8.0f },   { &FONT_BOOK_9, 9.0f },   { &FONT_BOOK_10, 10.0f }, { &FONT_BOOK_11, 11.0f },
    { &FONT_BOOK_12, 12.0f }, { &FONT_BOOK_13, 13.0f }, { &FONT_BOOK_14, 14.0f }, { &FONT_BOOK_15, 15.0f },
    { &FONT_BOOK_16, 16.0f }, { &FONT_BOOK_17, 17.0f }, { &FONT_BOOK_18, 18.0f }, { &FONT_BOOK_21, 21.0f },
    { &FONT_BOOK_24, 24.0f }, { &FONT_BOOK_27, 27.0f }, { &FONT_BOOK_30, 30.0f }, { &FONT_BOOK_35, 35.0f },
};

static const rung BOLD[] = {
    { &FONT_BOLD_8, 8.0f },   { &FONT_BOLD_10, 10.0f }, { &FONT_BOLD_11, 11.0f },   { &FONT_BOLD_13, 13.0f },
    { &FONT_BOLD_16, 16.0f }, { &FONT_BOLD_19, 19.0f }, { &FONT_BOLD_22, 22.0f },   { &FONT_BOLD_27, 27.0f },
    { &FONT_BOLD_32, 32.0f }, { &FONT_BOLD_35, 35.0f }, { &FONT_BOLD_38, 38.0f },   { &FONT_BOLD_42, 42.0f },
    { &FONT_BOLD_46, 46.0f }, { &FONT_BOLD_51, 51.0f }, { &FONT_BOLD_58, 58.0f },   { &FONT_BOLD_64, 64.0f },
    { &FONT_BOLD_70, 70.0f }, { &FONT_BOLD_80, 80.0f }, { &FONT_BOLD_89, 89.0f },   { &FONT_BOLD_102, 102.0f },
    { &FONT_BOLD_115, 115.0f },
};

#define COUNT(a) ((int)(sizeof(a) / sizeof((a)[0])))

/* a size may pass the one asked for by this share: a value's size is worked out to a fraction, and the baked
 * one just over it is often nearer than the one under it */
#define OVER 1.05f

#define ELLIPSIS "\xE2\x80\xA6"

static void ladder(letters_face face, const rung **r, int *n)
{
    if (face == FACE_BOLD) {
        *r = BOLD;
        *n = COUNT(BOLD);
    } else {
        *r = BOOK;
        *n = COUNT(BOOK);
    }
}

static const glyph_t *find(const font_t *f, uint32_t cp)
{
    int lo = 0;
    int hi = (int)f->count - 1;
    while (lo <= hi) {
        int mid = (lo + hi) / 2;
        uint32_t at = f->glyphs[mid].cp;
        if (at == cp) {
            return &f->glyphs[mid];
        }
        if (at < cp) {
            lo = mid + 1;
        } else {
            hi = mid - 1;
        }
    }
    return NULL;
}

/* every letter of the text is in the font */
static bool holds(const font_t *f, const char *text)
{
    if (text == NULL) {
        return true;
    }
    const char *s = text;
    while (*s) {
        uint32_t cp = utf8_next(&s);
        if (find(f, cp) == NULL) {
            return false;
        }
    }
    return true;
}

const font_t *letters_font(letters_face face, float size, const char *text)
{
    const rung *r;
    int n;
    ladder(face, &r, &n);
    const font_t *any = NULL;   /* the biggest up to the size, letters or not */
    for (int i = n - 1; i >= 0; i--) {
        if (r[i].em > size * OVER) {
            continue;
        }
        if (any == NULL) {
            any = r[i].font;
        }
        if (holds(r[i].font, text)) {
            return r[i].font;
        }
    }
    /* below the smallest, or no size up to it holds the letters: the smallest that does */
    for (int i = 0; i < n; i++) {
        if (holds(r[i].font, text)) {
            return any != NULL && r[i].em > size * OVER ? any : r[i].font;
        }
    }
    return any != NULL ? any : r[0].font;
}

const font_t *letters_font_within(letters_face face, float size, const char *text, int width)
{
    const rung *r;
    int n;
    ladder(face, &r, &n);
    const font_t *f = letters_font(face, size, text);
    for (int i = n - 1; i >= 0; i--) {
        if (r[i].font != f) {
            continue;
        }
        /* this one and the smaller ones that hold the letters, the first that fits */
        for (int j = i; j >= 0; j--) {
            if (holds(r[j].font, text) && letters_width(r[j].font, text) <= width) {
                return r[j].font;
            }
        }
        break;
    }
    return f;
}

float letters_per_em(letters_face face, const char *text)
{
    /* the biggest font that holds the letters measures best: its advances are rounded the least */
    const font_t *f = letters_font(face, 100000.0f, text);
    return (float)letters_width(f, text) / letters_em(f);
}

float letters_fit(letters_face face, const char *text, float width, float max)
{
    float wide = letters_per_em(face, text);
    if (wide <= 0.0f) {
        return max;
    }
    float size = width / wide;
    return size < max ? size : max;
}

const font_t *letters_smaller(letters_face face, const font_t *f, const char *text)
{
    const rung *r;
    int n;
    ladder(face, &r, &n);
    for (int i = n - 1; i >= 0; i--) {
        if (r[i].font != f) {
            continue;
        }
        for (int j = i - 1; j >= 0; j--) {
            if (holds(r[j].font, text)) {
                return r[j].font;
            }
        }
        break;
    }
    return f;
}

float letters_em(const font_t *f)
{
    for (int i = 0; i < COUNT(BOOK); i++) {
        if (BOOK[i].font == f) {
            return BOOK[i].em;
        }
    }
    for (int i = 0; i < COUNT(BOLD); i++) {
        if (BOLD[i].font == f) {
            return BOLD[i].em;
        }
    }
    return (float)f->line_h * 0.85f;
}

int letters_cap(const font_t *f)
{
    /* FontBake sets the line top just over the tallest of H, d and 0: the cap is from H's top down to the
     * baseline (a font of figures alone has no H, and its 0 is as tall) */
    const glyph_t *g = find(f, 'H');
    if (g == NULL) {
        g = find(f, '0');
    }
    if (g == NULL) {
        return (int)f->ascent;
    }
    return (int)f->ascent - (int)g->yo;
}

int letters_descent(const font_t *f)
{
    return (int)f->line_h - (int)f->ascent;
}

int letters_width(const font_t *f, const char *text)
{
    if (text == NULL || text[0] == '\0') {
        return 0;
    }
    return font_width(f, text);
}

/* the text's first `bytes` bytes with the spaces at their end taken off, and the ellipsis */
static void with_ellipsis(const char *text, int bytes, const char *ellipsis, letters_line out)
{
    while (bytes > 0 && text[bytes - 1] == ' ') {
        bytes--;
    }
    snprintf(out, LETTERS_LINE, "%.*s%s", bytes, text, ellipsis);
}

const char *letters_cut(const font_t *f, const char *text, int width, letters_line out)
{
    if (width <= 0 || text == NULL || text[0] == '\0') {
        out[0] = '\0';
        return out;
    }
    if (letters_width(f, text) <= width) {
        return text;
    }
    const char *ellipsis = find(f, 0x2026) != NULL ? ELLIPSIS : "...";

    /* where each letter starts, so a cut never splits one */
    int starts[LETTERS_LINE];
    int count = 0;
    const char *s = text;
    while (*s && count < LETTERS_LINE) {
        starts[count++] = (int)(s - text);
        utf8_next(&s);
    }
    for (int keep = count - 1; keep > 0; keep--) {
        if (starts[keep] >= LETTERS_LINE - 4) {
            continue;   /* no room for so much of it with the ellipsis */
        }
        with_ellipsis(text, starts[keep], ellipsis, out);
        if (letters_width(f, out) <= width) {
            return out;
        }
    }
    out[0] = '\0';
    return out;
}

static void copy_line(letters_line to, const char *from)
{
    snprintf(to, LETTERS_LINE, "%s", from);
}

int letters_wrap(const font_t *f, const char *text, int width, letters_line *lines, int most)
{
    if (most < 1) {
        return 0;
    }
    int n = 0;
    letters_line line = "";
    const char *s = text;
    while (*s) {
        while (*s == ' ') {
            s++;
        }
        if (*s == '\0') {
            break;
        }
        const char *end = s;
        while (*end && *end != ' ') {
            end++;
        }
        letters_line longer;
        if (line[0] != '\0') {
            snprintf(longer, LETTERS_LINE, "%s %.*s", line, (int)(end - s), s);
        } else {
            snprintf(longer, LETTERS_LINE, "%.*s", (int)(end - s), s);
        }
        if (line[0] == '\0' || letters_width(f, longer) <= width) {
            copy_line(line, longer);
            s = end;
            continue;
        }
        if (n == most - 1) {
            /* the last line: the rest of the words on it, cut */
            letters_line rest;
            snprintf(rest, LETTERS_LINE, "%s %s", line, s);
            letters_line cut;
            copy_line(lines[n], letters_cut(f, rest, width, cut));
            return n + 1;
        }
        copy_line(lines[n], line);
        n++;
        snprintf(line, LETTERS_LINE, "%.*s", (int)(end - s), s);
        s = end;
    }
    if (line[0] != '\0') {
        letters_line cut;
        copy_line(lines[n], letters_cut(f, line, width, cut));
        n++;
    }
    return n;
}

void letters_draw(canvas_t *cv, const font_t *f, const char *text, float x, float baseline, uint32_t colour,
                  letters_align align)
{
    if (text == NULL || text[0] == '\0') {
        return;
    }
    float left = x;
    if (align == ALIGN_CENTRE) {
        left = x - (float)letters_width(f, text) / 2.0f;
    } else if (align == ALIGN_RIGHT) {
        left = x - (float)letters_width(f, text);
    }
    int top = (int)lrintf(baseline) - (int)f->ascent;
    if (!gfx_touches(cv, top, top + (int)f->line_h)) {
        return;
    }
    font_text(cv, f, (int)lrintf(left), top, text, colour, 256);
}
