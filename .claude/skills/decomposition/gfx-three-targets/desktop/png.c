/* the smallest PNG writer that is still a PNG: deflate's stored blocks, no compression at all.
 * a 320x240 shot is about 230 KB; any viewer, browser or agent opens it. for smaller files see
 * OWLOS Flight Radar's tools/preview/png.inc, which compresses with its own deflate */
#include "png.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static uint32_t s_crc[256];

static void crc_init(void)
{
    for (uint32_t n = 0; n < 256; n++) {
        uint32_t c = n;
        for (int k = 0; k < 8; k++) {
            c = (c & 1) ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        }
        s_crc[n] = c;
    }
}

static uint32_t crc(uint32_t c, const uint8_t *p, size_t n)
{
    c ^= 0xFFFFFFFFu;
    while (n--) {
        c = s_crc[(c ^ *p++) & 255] ^ (c >> 8);
    }
    return c ^ 0xFFFFFFFFu;
}

static void be32(uint8_t *p, uint32_t v)
{
    p[0] = (uint8_t)(v >> 24);
    p[1] = (uint8_t)(v >> 16);
    p[2] = (uint8_t)(v >> 8);
    p[3] = (uint8_t)v;
}

static void chunk(FILE *f, const char *type, const uint8_t *data, uint32_t len)
{
    uint8_t h[8];
    be32(h, len);
    memcpy(h + 4, type, 4);
    fwrite(h, 1, 8, f);
    if (len) {
        fwrite(data, 1, len, f);
    }
    uint32_t c = crc(0, (const uint8_t *)type, 4);
    c = crc(c, data, len);
    be32(h, c);
    fwrite(h, 1, 4, f);
}

int png_write(const char *path, const uint8_t *rgba, int w, int h)
{
    if (!s_crc[1]) {
        crc_init();
    }
    /* the picture as PNG wants it: each row a filter byte (0, none) and then R G B */
    const size_t stride = (size_t)w * 3 + 1, raw_len = stride * (size_t)h;
    uint8_t *raw = malloc(raw_len);
    if (!raw) {
        return 0;
    }
    for (int y = 0; y < h; y++) {
        uint8_t *d = raw + (size_t)y * stride;
        *d++ = 0;
        for (int x = 0; x < w; x++) {
            const uint8_t *s = rgba + ((size_t)y * w + x) * 4;
            *d++ = s[0];
            *d++ = s[1];
            *d++ = s[2];
        }
    }
    /* zlib: a two byte head, stored blocks of up to 65535 bytes (each: last flag, its length and
     * that length inverted), then the Adler-32 of what was stored */
    const size_t blocks = raw_len / 65535 + 1;
    uint8_t *z = malloc(2 + raw_len + blocks * 5 + 4), *p = z;
    if (!z) {
        free(raw);
        return 0;
    }
    *p++ = 0x78;
    *p++ = 0x01;
    for (size_t at = 0; at < raw_len;) {
        size_t n = raw_len - at > 65535 ? 65535 : raw_len - at;
        *p++ = (uint8_t)(at + n >= raw_len ? 1 : 0);
        *p++ = (uint8_t)n;
        *p++ = (uint8_t)(n >> 8);
        *p++ = (uint8_t)~n;
        *p++ = (uint8_t)(~n >> 8);
        memcpy(p, raw + at, n);
        p += n;
        at += n;
    }
    uint32_t a = 1, b = 0;
    for (size_t i = 0; i < raw_len; i++) {
        a = (a + raw[i]) % 65521u;
        b = (b + a) % 65521u;
    }
    be32(p, (b << 16) | a);
    p += 4;
    FILE *f = fopen(path, "wb");
    if (!f) {
        free(raw);
        free(z);
        return 0;
    }
    static const uint8_t sig[8] = { 137, 80, 78, 71, 13, 10, 26, 10 };
    fwrite(sig, 1, 8, f);
    uint8_t ihdr[13];
    be32(ihdr, (uint32_t)w);
    be32(ihdr + 4, (uint32_t)h);
    ihdr[8] = 8;                                       /* 8 bits a channel */
    ihdr[9] = 2;                                       /* R G B */
    ihdr[10] = 0;
    ihdr[11] = 0;
    ihdr[12] = 0;
    chunk(f, "IHDR", ihdr, 13);
    chunk(f, "IDAT", z, (uint32_t)(p - z));
    chunk(f, "IEND", 0, 0);
    fclose(f);
    free(raw);
    free(z);
    return 1;
}
