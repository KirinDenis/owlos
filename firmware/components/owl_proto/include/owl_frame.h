// A display's picture as it comes (docs/PROTOCOL.md 8): a ViewOwl frame,
// read as its bytes arrive and handed on as pixels, row after row, from the
// top left corner. Nothing holds the whole picture: the palette, one block of
// 4096 pixels and a few hundred pixels on their way out - about 9 KB for any
// size of display.
#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#define OWL_FRAME_BLOCK 4096
/** The work memory a frame needs: one block's bytes and its pixels' indices. */
#define OWL_FRAME_WORK (OWL_FRAME_BLOCK * 2)
#define OWL_FRAME_RUN 256

/** Pixels on their way to the display, 5-6-5. */
typedef void (*owl_pixels_fn)(void *ctx, const uint16_t *px, size_t n);

typedef struct {
    uint8_t stage;
    uint8_t flag;
    uint16_t colours;
    uint16_t palette[255];
    uint8_t field[2];
    uint8_t field_got;
    uint16_t blocks;
    uint16_t block;
    uint16_t block_size;
    bool stored;
    uint16_t block_got;
    uint8_t *bytes;             // one block's bytes as they came
    uint8_t *indices;           // the block's pixels as palette indices
    uint32_t pixels;            // the display's
    uint32_t done;              // pixels handed on
    uint16_t run[OWL_FRAME_RUN];
    uint16_t run_n;
    owl_pixels_fn emit;
    void *ctx;
} owl_frame;

/** A new frame of this many pixels; work is OWL_FRAME_WORK bytes the caller keeps until the end. */
void owl_frame_begin(owl_frame *f, uint32_t pixels, uint8_t *work, owl_pixels_fn emit, void *ctx);

/** The next bytes of the frame; false once the frame is found wrong (the rest is then ignored). */
bool owl_frame_feed(owl_frame *f, const uint8_t *bytes, size_t n);

/** True when the frame came whole: every pixel, and nothing over. */
bool owl_frame_end(owl_frame *f);

/**
 * An LZ4 block (the raw block format) unpacked into out; true only when it
 * makes exactly out_len bytes from exactly in_len.
 */
bool owl_lz4_unpack(const uint8_t *in, size_t in_len, uint8_t *out, size_t out_len);
