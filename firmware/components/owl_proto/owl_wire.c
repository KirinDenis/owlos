#include "owl_wire.h"

#include <string.h>

void owl_w_init(owl_w *w, uint8_t *buf, size_t cap)
{
    w->p = buf;
    w->cap = cap;
    w->len = 0;
    w->bad = false;
}

static uint8_t *room(owl_w *w, size_t n)
{
    if (w->bad || w->cap - w->len < n) {
        w->bad = true;
        return NULL;
    }
    uint8_t *at = w->p + w->len;
    w->len += n;
    return at;
}

void owl_w_u8(owl_w *w, uint8_t v)
{
    uint8_t *at = room(w, 1);
    if (at) {
        at[0] = v;
    }
}

void owl_w_u16(owl_w *w, uint16_t v)
{
    uint8_t *at = room(w, 2);
    if (at) {
        owl_put_u16(at, v);
    }
}

void owl_w_u32(owl_w *w, uint32_t v)
{
    uint8_t *at = room(w, 4);
    if (at) {
        owl_put_u32(at, v);
    }
}

void owl_w_u64(owl_w *w, uint64_t v)
{
    owl_w_u32(w, (uint32_t)v);
    owl_w_u32(w, (uint32_t)(v >> 32));
}

void owl_w_i8(owl_w *w, int8_t v)
{
    owl_w_u8(w, (uint8_t)v);
}

void owl_w_i16(owl_w *w, int16_t v)
{
    owl_w_u16(w, (uint16_t)v);
}

void owl_w_i32(owl_w *w, int32_t v)
{
    owl_w_u32(w, (uint32_t)v);
}

void owl_w_f32(owl_w *w, float v)
{
    uint32_t bits;
    memcpy(&bits, &v, 4);
    owl_w_u32(w, bits);
}

void owl_w_bytes(owl_w *w, const void *bytes, size_t n)
{
    uint8_t *at = room(w, n);
    if (at && n > 0) {
        memcpy(at, bytes, n);
    }
}

void owl_w_str8(owl_w *w, const char *s)
{
    size_t n = s ? strlen(s) : 0;
    if (n > 255) {
        w->bad = true;
        return;
    }
    owl_w_u8(w, (uint8_t)n);
    owl_w_bytes(w, s, n);
}

size_t owl_str8_size(const char *s)
{
    return 1 + (s ? strlen(s) : 0);
}

void owl_r_init(owl_r *r, const uint8_t *bytes, size_t len)
{
    r->p = bytes;
    r->len = len;
    r->at = 0;
    r->bad = false;
}

static const uint8_t *take(owl_r *r, size_t n)
{
    if (r->bad || r->len - r->at < n) {
        r->bad = true;
        return NULL;
    }
    const uint8_t *at = r->p + r->at;
    r->at += n;
    return at;
}

uint8_t owl_r_u8(owl_r *r)
{
    const uint8_t *at = take(r, 1);
    return at ? at[0] : 0;
}

uint16_t owl_r_u16(owl_r *r)
{
    const uint8_t *at = take(r, 2);
    return at ? owl_get_u16(at) : 0;
}

uint32_t owl_r_u32(owl_r *r)
{
    const uint8_t *at = take(r, 4);
    return at ? owl_get_u32(at) : 0;
}

uint64_t owl_r_u64(owl_r *r)
{
    uint64_t low = owl_r_u32(r);
    uint64_t high = owl_r_u32(r);
    return low | (high << 32);
}

int8_t owl_r_i8(owl_r *r)
{
    return (int8_t)owl_r_u8(r);
}

int16_t owl_r_i16(owl_r *r)
{
    return (int16_t)owl_r_u16(r);
}

int32_t owl_r_i32(owl_r *r)
{
    return (int32_t)owl_r_u32(r);
}

float owl_r_f32(owl_r *r)
{
    uint32_t bits = owl_r_u32(r);
    float v;
    memcpy(&v, &bits, 4);
    return v;
}

void owl_r_bytes(owl_r *r, void *out, size_t n)
{
    const uint8_t *at = take(r, n);
    if (at) {
        memcpy(out, at, n);
    } else if (n > 0) {
        memset(out, 0, n);
    }
}

void owl_r_str8(owl_r *r, char *out, size_t cap)
{
    out[0] = 0;
    size_t n = owl_r_u8(r);
    const uint8_t *at = take(r, n);
    if (!at) {
        return;
    }
    if (n + 1 > cap || memchr(at, 0, n) != NULL) {
        r->bad = true;
        return;
    }
    memcpy(out, at, n);
    out[n] = 0;
}

size_t owl_r_left(const owl_r *r)
{
    return r->bad ? 0 : r->len - r->at;
}

bool owl_r_done(const owl_r *r)
{
    return !r->bad && r->at == r->len;
}

uint16_t owl_get_u16(const uint8_t *p)
{
    return (uint16_t)(p[0] | (p[1] << 8));
}

uint32_t owl_get_u32(const uint8_t *p)
{
    return (uint32_t)p[0] | ((uint32_t)p[1] << 8) | ((uint32_t)p[2] << 16) | ((uint32_t)p[3] << 24);
}

void owl_put_u16(uint8_t *p, uint16_t v)
{
    p[0] = (uint8_t)v;
    p[1] = (uint8_t)(v >> 8);
}

void owl_put_u32(uint8_t *p, uint32_t v)
{
    p[0] = (uint8_t)v;
    p[1] = (uint8_t)(v >> 8);
    p[2] = (uint8_t)(v >> 16);
    p[3] = (uint8_t)(v >> 24);
}
