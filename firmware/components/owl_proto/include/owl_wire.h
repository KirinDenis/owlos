// The protocol's bytes (docs/PROTOCOL.md 1): little-endian integers, str8
// strings. A writer and a reader over a buffer the caller owns. A mistake -
// past the end, a string too long - is kept in `bad` and every later call
// does nothing, so a message is written or read whole and checked once at
// the end.
#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

typedef struct {
    uint8_t *p;
    size_t cap;
    size_t len;
    bool bad;
} owl_w;

typedef struct {
    const uint8_t *p;
    size_t len;
    size_t at;
    bool bad;
} owl_r;

void owl_w_init(owl_w *w, uint8_t *buf, size_t cap);
void owl_w_u8(owl_w *w, uint8_t v);
void owl_w_u16(owl_w *w, uint16_t v);
void owl_w_u32(owl_w *w, uint32_t v);
void owl_w_u64(owl_w *w, uint64_t v);
void owl_w_i8(owl_w *w, int8_t v);
void owl_w_i16(owl_w *w, int16_t v);
void owl_w_i32(owl_w *w, int32_t v);
void owl_w_f32(owl_w *w, float v);
void owl_w_bytes(owl_w *w, const void *bytes, size_t n);
/** A str8: its length in a byte, then its bytes; more than 255 bytes is a mistake. */
void owl_w_str8(owl_w *w, const char *s);
/** The bytes a str8 of this string takes. */
size_t owl_str8_size(const char *s);

void owl_r_init(owl_r *r, const uint8_t *bytes, size_t len);
uint8_t owl_r_u8(owl_r *r);
uint16_t owl_r_u16(owl_r *r);
uint32_t owl_r_u32(owl_r *r);
uint64_t owl_r_u64(owl_r *r);
int8_t owl_r_i8(owl_r *r);
int16_t owl_r_i16(owl_r *r);
int32_t owl_r_i32(owl_r *r);
float owl_r_f32(owl_r *r);
void owl_r_bytes(owl_r *r, void *out, size_t n);
/**
 * A str8 into out (cap bytes with its ending zero). A string longer than
 * out holds is a mistake; so is one with a zero byte inside.
 */
void owl_r_str8(owl_r *r, char *out, size_t cap);
/** Bytes not read yet. */
size_t owl_r_left(const owl_r *r);
/** Read whole and nothing over. */
bool owl_r_done(const owl_r *r);

uint16_t owl_get_u16(const uint8_t *p);
uint32_t owl_get_u32(const uint8_t *p);
void owl_put_u16(uint8_t *p, uint16_t v);
void owl_put_u32(uint8_t *p, uint32_t v);
