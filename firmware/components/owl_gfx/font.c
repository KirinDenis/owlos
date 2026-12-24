#include "font.h"
#include <string.h>

/* --- MICRO, the HUD font from my OWL FLY game ---
 * first 41 glyphs are resource 1 of CITY.DAT, copied byte for byte.
 * 6 rows per glyph, bits 7..5 are the 3 columns. signs after '.' are new,
 * drawn for the radar in the same 3x5 grid */
static const uint8_t MICRO[][6] = {
    {0xE0,0xA0,0xA0,0xA0,0xE0,0x00}, /* '0' */
    {0x40,0xC0,0x40,0x40,0xE0,0x00}, /* '1' */
    {0xE0,0x20,0xE0,0x80,0xE0,0x00}, /* '2' */
    {0xE0,0x20,0xE0,0x20,0xE0,0x00}, /* '3' */
    {0xA0,0xA0,0xE0,0x20,0x20,0x00}, /* '4' */
    {0xE0,0x80,0xE0,0x20,0xE0,0x00}, /* '5' */
    {0xE0,0x80,0xE0,0xA0,0xE0,0x00}, /* '6' */
    {0xE0,0x20,0x40,0x40,0x40,0x00}, /* '7' */
    {0xE0,0xA0,0xE0,0xA0,0xE0,0x00}, /* '8' */
    {0xE0,0xA0,0xE0,0x20,0xE0,0x00}, /* '9' */
    {0x40,0xA0,0xE0,0xA0,0xA0,0x00}, /* 'A' */
    {0xC0,0xA0,0xC0,0xA0,0xC0,0x00}, /* 'B' */
    {0x60,0x80,0x80,0x80,0x60,0x00}, /* 'C' */
    {0xC0,0xA0,0xA0,0xA0,0xC0,0x00}, /* 'D' */
    {0xE0,0x80,0xC0,0x80,0xE0,0x00}, /* 'E' */
    {0xE0,0x80,0xC0,0x80,0x80,0x00}, /* 'F' */
    {0x60,0x80,0xA0,0xA0,0x60,0x00}, /* 'G' */
    {0xA0,0xA0,0xE0,0xA0,0xA0,0x00}, /* 'H' */
    {0xE0,0x40,0x40,0x40,0xE0,0x00}, /* 'I' */
    {0x20,0x20,0x20,0xA0,0x40,0x00}, /* 'J' */
    {0xA0,0xC0,0x80,0xC0,0xA0,0x00}, /* 'K' */
    {0x80,0x80,0x80,0x80,0xE0,0x00}, /* 'L' */
    {0xA0,0xE0,0xA0,0xA0,0xA0,0x00}, /* 'M' */
    {0xE0,0xA0,0xA0,0xA0,0xA0,0x00}, /* 'N' */
    {0xE0,0xA0,0xA0,0xA0,0xE0,0x00}, /* 'O' */
    {0xE0,0xA0,0xE0,0x80,0x80,0x00}, /* 'P' */
    {0xE0,0xA0,0xA0,0xE0,0x20,0x00}, /* 'Q' */
    {0xC0,0xA0,0xC0,0xA0,0xA0,0x00}, /* 'R' */
    {0xE0,0x80,0xE0,0x20,0xE0,0x00}, /* 'S' */
    {0xE0,0x40,0x40,0x40,0x40,0x00}, /* 'T' */
    {0xA0,0xA0,0xA0,0xA0,0xE0,0x00}, /* 'U' */
    {0xA0,0xA0,0xA0,0xA0,0x40,0x00}, /* 'V' */
    {0xA0,0xA0,0xA0,0xE0,0xA0,0x00}, /* 'W' */
    {0xA0,0xA0,0x40,0xA0,0xA0,0x00}, /* 'X' */
    {0xA0,0xA0,0x40,0x40,0x40,0x00}, /* 'Y' */
    {0xE0,0x20,0x40,0x80,0xE0,0x00}, /* 'Z' */
    {0x00,0x40,0xE0,0x40,0x00,0x00}, /* '+' */
    {0x00,0x00,0xE0,0x00,0x00,0x00}, /* '-' */
    {0x00,0x40,0x00,0x40,0x00,0x00}, /* ':' */
    {0xA0,0x20,0x40,0x80,0xA0,0x00}, /* '%' */
    {0x00,0x00,0x00,0x00,0x40,0x00}, /* '.' */
    /* --- drawn for RadarScan --- */
    {0x20,0x20,0x40,0x80,0x80,0x00}, /* '/' */
    {0x40,0xA0,0x40,0x00,0x00,0x00}, /* '*' as a degree sign */
    {0x20,0x40,0x80,0x40,0x20,0x00}, /* '<' */
    {0x80,0x40,0x20,0x40,0x80,0x00}, /* '>' */
    {0x00,0xE0,0x00,0xE0,0x00,0x00}, /* '=' */
    {0x40,0x80,0x80,0x80,0x40,0x00}, /* '(' */
    {0x40,0x20,0x20,0x20,0x40,0x00}, /* ')' */
    {0x40,0x40,0x40,0x00,0x40,0x00}, /* '!' */
    {0xE0,0x20,0x60,0x00,0x40,0x00}, /* '?' */
    {0x00,0x00,0x00,0x00,0x40,0x80}, /* ',' */
    {0x40,0x40,0x00,0x00,0x00,0x00}, /* '\'' */
    {0xC0,0x80,0x80,0x80,0xC0,0x00}, /* '[' */
    {0x60,0x20,0x20,0x20,0x60,0x00}, /* ']' */
    {0x00,0x00,0x00,0x00,0xE0,0x00}, /* '_' */
    {0xA0,0xE0,0xA0,0xE0,0xA0,0x00}, /* '#' */
    {0x00,0x00,0xC0,0x60,0x00,0x00}, /* '~' */
    {0x40,0x40,0x40,0x40,0x40,0x00}, /* '|' */
    {0x40,0xE0,0x00,0x00,0x00,0x00}, /* '^' */
};

static int micro_index(unsigned char ch)
{
    if (ch >= '0' && ch <= '9') return ch - '0';
    if (ch >= 'A' && ch <= 'Z') return ch - 'A' + 10;
    if (ch >= 'a' && ch <= 'z') return ch - 'a' + 10;   // no lower case, use caps
    static const char signs[] = "+-:%./*<>=()!?,'[]_#~|^";
    const char *p = strchr(signs, ch);
    return (p && ch) ? 36 + (int)(p - signs) : -1;      // careful: strchr finds the '\0' too
}

GFX_HOT int micro_text(canvas_t *cv, int x, int y, const char *s, uint32_t c, int a, int scale)
{
    int x0 = x;
    /* not in this strip, just measure. a row more each way: on the glass the smooth font's slash stands a pixel over its
     * capitals, and a strip ending there lost it */
    if (!gfx_touches(cv, y - 1, y + MICRO_H * scale + 1)) return micro_width(s, scale);
    for (; *s; s++, x += MICRO_ADV * scale) {
        int gi = micro_index((unsigned char)*s);
        if (gi < 0) continue;
        const uint8_t *g = MICRO[gi];
        for (int r = 0; r < 6; r++) {
            uint8_t bits = g[r];
            if (!bits) continue;
            for (int sy = 0; sy < scale; sy++) {
                uint32_t *row = gfx_row(cv, y + r * scale + sy);
                if (!row) continue;
                for (int col = 0; col < 3; col++) {
                    if (!(bits & (0x80 >> col))) continue;
                    for (int sx = 0; sx < scale; sx++) {
                        int px = x + col * scale + sx;
                        if (px >= 0 && px < cv->w)
                            row[px] = a >= 256 ? c : gfx_mix(row[px], c, (uint32_t)a);
                    }
                }
            }
        }
    }
    return x - x0 - scale;   // no gap after the last char
}

/* --- UTF-8 and the baked fonts --- */

uint32_t utf8_next(const char **s)
{
    const unsigned char *p = (const unsigned char *)*s;
    uint32_t c = *p++;
    int more = 0;
    if (c < 0x80) more = 0;
    else if ((c & 0xE0) == 0xC0) { c &= 0x1F; more = 1; }
    else if ((c & 0xF0) == 0xE0) { c &= 0x0F; more = 2; }
    else if ((c & 0xF8) == 0xF0) { c &= 0x07; more = 3; }
    else { *s = (const char *)p; return '?'; }
    while (more--) {
        if ((*p & 0xC0) != 0x80) { *s = (const char *)p; return '?'; }
        c = (c << 6) | (*p++ & 0x3F);
    }
    *s = (const char *)p;
    return c;
}

static const glyph_t *find_glyph(const font_t *f, uint32_t cp)
{
    int lo = 0, hi = f->count - 1;
    while (lo <= hi) {
        int mid = (lo + hi) >> 1;
        uint32_t m = f->glyphs[mid].cp;
        if (m == cp) return &f->glyphs[mid];
        if (m < cp) lo = mid + 1; else hi = mid - 1;
    }
    return 0;
}

static const glyph_t *glyph_or_fallback(const font_t *f, uint32_t cp)
{
    const glyph_t *g = find_glyph(f, cp);
    if (!g && cp >= 0x80) g = find_glyph(f, '?');   // emoji and such
    return g;
}

/* text loop for all baked fonts. limit = first column that must stay clear (or big
 * number). NOTE: cut names fade out over the last FADE px instead of "...", at six pixels
 * ellipsis looks like underscore and "Byt_Sokol_" could be a real network name */
#define FADE 12
GFX_HOT static int draw_text(canvas_t *cv, const font_t *f, int x, int y, const char *utf8, uint32_t c, int a,
                     int limit, int fade)
{
    int x0 = x;
    int hit = y + f->line_h >= cv->y0 && y < cv->y0 + cv->h;
    while (*utf8) {
        const glyph_t *g = glyph_or_fallback(f, utf8_next(&utf8));
        if (!g) continue;
        if (x + g->xo >= limit) break;
        if (hit && g->w) {
            int stride = (g->w + 1) >> 1;
            const uint8_t *bits = f->bitmap + g->off;
            for (int r = 0; r < g->h; r++) {
                uint32_t *row = gfx_row(cv, y + g->yo + r);
                if (!row) continue;
                const uint8_t *b = bits + r * stride;
                for (int col = 0; col < g->w; col++) {
                    unsigned v = (b[col >> 1] >> ((col & 1) ? 0 : 4)) & 15;
                    if (!v) continue;
                    int px = x + g->xo + col;
                    if (px < 0 || px >= cv->w || px >= limit) continue;
                    int k = (a * (int)(v * 17 + 1)) >> 8;   // v*17+1: 15 -> 256
                    if (fade && px > limit - FADE) k = k * (limit - px) / FADE;
                    if (k > 0) row[px] = gfx_mix(row[px], c, (uint32_t)k);
                }
            }
        }
        x += g->adv;
    }
    return (x < limit ? x : limit) - x0;
}

int font_text(canvas_t *cv, const font_t *f, int x, int y, const char *utf8, uint32_t c, int a)
{
    return draw_text(cv, f, x, y, utf8, c, a, 1 << 20, 0);   // no limit
}

/* the big radar's labels: drawn nine times each they were half the moving layer's time. the letters' coverage is laid out
 * once for the band's rows, then each pixel takes the rim (what its eight neighbours' coverage leaves of what is under,
 * as eight passes would) and the ink over it */
int font_text_rim(canvas_t *cv, const font_t *f, int x, int y, const char *utf8, uint32_t c, int a, uint32_t rc, int ra,
                  uint8_t *m, int size)
{
    static const int8_t D[8][2] = { { -1, -1 }, { 0, -1 }, { 1, -1 }, { -1, 0 }, { 1, 0 }, { -1, 1 }, { 0, 1 }, { 1, 1 } };
    int pen = x, gx0 = 1 << 20, gx1 = -(1 << 20), gy0 = 1 << 20, gy1 = -(1 << 20);
    for (const char *s = utf8; *s;) {                  // the letters' box
        const glyph_t *g = glyph_or_fallback(f, utf8_next(&s));
        if (!g) continue;
        if (g->w) {
            if (pen + g->xo < gx0) gx0 = pen + g->xo;
            if (pen + g->xo + g->w > gx1) gx1 = pen + g->xo + g->w;
            if (g->yo < gy0) gy0 = g->yo;
            if (g->yo + g->h > gy1) gy1 = g->yo + g->h;
        }
        pen += g->adv;
    }
    if (gx1 <= gx0) return pen - x;
    // the box, a pixel more each way for the rim and one of nothing round that: every pixel's neighbours are in m
    const int bx = gx0 - 2, by = y + gy0 - 2, bw = gx1 - gx0 + 4, bh = gy1 - gy0 + 4;
    if (m == NULL || bw * bh > size) {
        for (int k = 0; k < 8; k++) draw_text(cv, f, x + D[k][0], y + D[k][1], utf8, rc, ra, 1 << 20, 0);
        return draw_text(cv, f, x, y, utf8, c, a, 1 << 20, 0);
    }
    const int r0 = by + 1 > cv->y0 ? by + 1 : cv->y0, r1 = by + bh - 1 < cv->y0 + cv->h ? by + bh - 1 : cv->y0 + cv->h;
    if (r0 >= r1) return pen - x;
    memset(m, 0, (size_t)bw * (size_t)bh);
    pen = x;
    for (const char *s = utf8; *s;) {                  // the letters' coverage, 0..15, in the rows the band needs
        const glyph_t *g = glyph_or_fallback(f, utf8_next(&s));
        if (!g) continue;
        const int stride = (g->w + 1) >> 1;
        const uint8_t *bits = f->bitmap + g->off;
        for (int r = 0; r < g->h; r++) {
            const int gy = y + g->yo + r;
            if (gy < r0 - 1 || gy > r1) continue;
            uint8_t *o = m + (gy - by) * bw + (pen + g->xo - bx);
            const uint8_t *b = bits + r * stride;
            for (int col = 0; col < g->w; col++) {
                const uint8_t v = (uint8_t)((b[col >> 1] >> ((col & 1) ? 0 : 4)) & 15);
                if (v > o[col]) o[col] = v;
            }
        }
        pen += g->adv;
    }
    int keep[16], ink[16];                             // a coverage's: what the rim leaves of what is under; the ink's share
    for (int v = 0; v < 16; v++) {
        keep[v] = 256 - ((ra * (v * 17 + 1)) >> 8);
        ink[v] = (a * (v * 17 + 1)) >> 8;
    }
    for (int yy = r0; yy < r1; yy++) {
        uint32_t *row = gfx_row(cv, yy);
        if (!row) continue;
        const uint8_t *mid = m + (yy - by) * bw, *up = mid - bw, *dn = mid + bw;
        for (int i = 1; i < bw - 1; i++) {
            if (!(up[i - 1] | up[i] | up[i + 1] | mid[i - 1] | mid[i] | mid[i + 1] | dn[i - 1] | dn[i] | dn[i + 1])) continue;
            const int px = bx + i;
            if (px < 0 || px >= cv->w) continue;
            int k = 256;
            k = (k * keep[up[i - 1]]) >> 8;
            k = (k * keep[up[i]]) >> 8;
            k = (k * keep[up[i + 1]]) >> 8;
            k = (k * keep[mid[i - 1]]) >> 8;
            k = (k * keep[mid[i + 1]]) >> 8;
            k = (k * keep[dn[i - 1]]) >> 8;
            k = (k * keep[dn[i]]) >> 8;
            k = (k * keep[dn[i + 1]]) >> 8;
            uint32_t p = row[px];
            if (k < 256) p = gfx_mix(p, rc, (uint32_t)(256 - k));
            if (ink[mid[i]] > 0) p = gfx_mix(p, c, (uint32_t)ink[mid[i]]);
            row[px] = p;
        }
    }
    return pen - x;
}

int font_text_clip(canvas_t *cv, const font_t *f, int x, int y, const char *utf8, uint32_t c, int a, int maxw)
{
    int cut = font_width(f, utf8) > maxw;
    return draw_text(cv, f, x, y, utf8, c, a, x + maxw, cut);
}

/* the same turned a quarter clockwise, read downwards, the letters' tops to the right: x the right edge of its
 * line, the pen going down from y. back: how far down */
int font_text_down(canvas_t *cv, const font_t *f, int x, int y, const char *utf8, uint32_t c)
{
    int pen = 0;
    while (*utf8) {
        const glyph_t *g = glyph_or_fallback(f, utf8_next(&utf8));
        if (!g) continue;
        const int stride = (g->w + 1) >> 1;
        const uint8_t *bits = f->bitmap + g->off;
        for (int col = 0; col < g->w; col++) {
            uint32_t *row = gfx_row(cv, y + pen + g->xo + col);
            if (!row) continue;
            for (int r = 0; r < g->h; r++) {
                const unsigned v = (bits[r * stride + (col >> 1)] >> ((col & 1) ? 0 : 4)) & 15;
                const int px = x - (g->yo + r);
                if (v && px >= 0 && px < cv->w) row[px] = gfx_mix(row[px], c, v * 17 + 1);
            }
        }
        pen += g->adv;
    }
    return pen;
}

int font_width(const font_t *f, const char *utf8)
{
    int w = 0;
    while (*utf8) {
        const glyph_t *g = glyph_or_fallback(f, utf8_next(&utf8));
        if (g) w += g->adv;
    }
    return w;
}
