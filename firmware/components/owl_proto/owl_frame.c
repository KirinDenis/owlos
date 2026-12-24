#include "owl_frame.h"

#include <string.h>

enum {
    STAGE_FLAG,
    STAGE_COLOURS,
    STAGE_PALETTE,
    STAGE_BLOCKS,
    STAGE_SIZE,
    STAGE_BYTES,
    STAGE_RAW,
    STAGE_END,
    STAGE_BAD,
};

#define FLAG_RAW 0x00
#define FLAG_PALETTE_LZ4 0x03
#define STORED 0x8000

void owl_frame_begin(owl_frame *f, uint32_t pixels, uint8_t *work, owl_pixels_fn emit, void *ctx)
{
    memset(f, 0, sizeof *f);
    f->stage = STAGE_FLAG;
    f->bytes = work;
    f->indices = work + OWL_FRAME_BLOCK;
    f->pixels = pixels;
    f->emit = emit;
    f->ctx = ctx;
}

static void flush(owl_frame *f)
{
    if (f->run_n > 0) {
        f->emit(f->ctx, f->run, f->run_n);
        f->run_n = 0;
    }
}

static void pixel(owl_frame *f, uint16_t c)
{
    f->run[f->run_n++] = c;
    f->done++;
    if (f->run_n == OWL_FRAME_RUN) {
        flush(f);
    }
}

/** The pixels of the block just whole. */
static bool block_done(owl_frame *f)
{
    uint32_t left = f->pixels - f->done;
    size_t length = left < OWL_FRAME_BLOCK ? left : OWL_FRAME_BLOCK;
    const uint8_t *indices = f->bytes;
    if (length == 0) {
        return false;
    }
    if (f->stored) {
        if (f->block_size != length) {
            return false;
        }
    } else {
        if (!owl_lz4_unpack(f->bytes, f->block_size, f->indices, length)) {
            return false;
        }
        indices = f->indices;
    }
    for (size_t i = 0; i < length; i++) {
        if (indices[i] >= f->colours) {
            return false;
        }
        pixel(f, f->palette[indices[i]]);
    }
    f->block++;
    return true;
}

bool owl_frame_feed(owl_frame *f, const uint8_t *bytes, size_t n)
{
    size_t i = 0;
    while (i < n && f->stage != STAGE_BAD) {
        uint8_t b = bytes[i];
        switch (f->stage) {
        case STAGE_FLAG:
            f->flag = b;
            i++;
            if (b == FLAG_PALETTE_LZ4) {
                f->stage = STAGE_COLOURS;
            } else if (b == FLAG_RAW) {
                f->stage = f->pixels > 0 ? STAGE_RAW : STAGE_END;
            } else {
                f->stage = STAGE_BAD;
            }
            break;
        case STAGE_COLOURS:
            f->colours = b;
            i++;
            f->stage = b == 0 ? STAGE_BAD : STAGE_PALETTE;
            break;
        case STAGE_PALETTE:
            // each colour high byte first
            f->field[f->field_got++] = b;
            i++;
            if (f->field_got == 2) {
                f->palette[f->block++] = (uint16_t)((f->field[0] << 8) | f->field[1]);
                f->field_got = 0;
                if (f->block == f->colours) {
                    f->block = 0;
                    f->stage = STAGE_BLOCKS;
                }
            }
            break;
        case STAGE_BLOCKS:
            f->field[f->field_got++] = b;
            i++;
            if (f->field_got == 2) {
                f->blocks = (uint16_t)(f->field[0] | (f->field[1] << 8));
                f->field_got = 0;
                f->stage = f->blocks == 0 ? (f->pixels == 0 ? STAGE_END : STAGE_BAD) : STAGE_SIZE;
            }
            break;
        case STAGE_SIZE:
            f->field[f->field_got++] = b;
            i++;
            if (f->field_got == 2) {
                uint16_t field = (uint16_t)(f->field[0] | (f->field[1] << 8));
                f->field_got = 0;
                f->stored = (field & STORED) != 0;
                f->block_size = (uint16_t)(field & 0x7FFF);
                f->block_got = 0;
                if (f->block_size == 0 || f->block_size > OWL_FRAME_BLOCK || f->block >= f->blocks) {
                    f->stage = STAGE_BAD;
                } else {
                    f->stage = STAGE_BYTES;
                }
            }
            break;
        case STAGE_BYTES: {
            size_t want = f->block_size - f->block_got;
            size_t have = n - i;
            size_t take = have < want ? have : want;
            memcpy(f->bytes + f->block_got, bytes + i, take);
            f->block_got = (uint16_t)(f->block_got + take);
            i += take;
            if (f->block_got == f->block_size) {
                if (!block_done(f)) {
                    f->stage = STAGE_BAD;
                } else {
                    f->stage = f->block == f->blocks ? STAGE_END : STAGE_SIZE;
                }
            }
            break;
        }
        case STAGE_RAW:
            // each pixel high byte first
            f->field[f->field_got++] = b;
            i++;
            if (f->field_got == 2) {
                f->field_got = 0;
                pixel(f, (uint16_t)((f->field[0] << 8) | f->field[1]));
                if (f->done == f->pixels) {
                    f->stage = STAGE_END;
                }
            }
            break;
        case STAGE_END:
            // a byte after the last pixel: not the frame of this display
            f->stage = STAGE_BAD;
            break;
        default:
            break;
        }
    }
    if (f->stage == STAGE_BAD) {
        f->run_n = 0;
        return false;
    }
    flush(f);
    return true;
}

bool owl_frame_end(owl_frame *f)
{
    return f->stage == STAGE_END && f->done == f->pixels;
}

bool owl_lz4_unpack(const uint8_t *in, size_t in_len, uint8_t *out, size_t out_len)
{
    size_t ip = 0;
    size_t op = 0;
    while (ip < in_len) {
        uint8_t token = in[ip++];
        size_t literals = token >> 4;
        if (literals == 15) {
            uint8_t more;
            do {
                if (ip >= in_len) {
                    return false;
                }
                more = in[ip++];
                literals += more;
            } while (more == 255);
        }
        if (literals > in_len - ip || literals > out_len - op) {
            return false;
        }
        memcpy(out + op, in + ip, literals);
        ip += literals;
        op += literals;
        if (ip == in_len) {
            break;                          // the last sequence has only its literals
        }
        if (in_len - ip < 2) {
            return false;
        }
        size_t offset = (size_t)(in[ip] | (in[ip + 1] << 8));
        ip += 2;
        if (offset == 0 || offset > op) {
            return false;
        }
        size_t match = token & 15;
        if (match == 15) {
            uint8_t more;
            do {
                if (ip >= in_len) {
                    return false;
                }
                more = in[ip++];
                match += more;
            } while (more == 255);
        }
        match += 4;
        if (match > out_len - op) {
            return false;
        }
        // byte by byte: a match may overlap what it makes
        for (size_t k = 0; k < match; k++) {
            out[op] = out[op - offset];
            op++;
        }
    }
    return op == out_len;
}
