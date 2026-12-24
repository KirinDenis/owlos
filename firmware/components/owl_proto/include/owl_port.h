// What the protocol needs from the machine it runs on: AES-128-GCM,
// HMAC-SHA256 and random bytes. The firmware gives them with mbedTLS and the
// chip's random number generator (firmware/main/port_esp.c), the PC board
// with Windows' own (firmware/pc/port_win.c). Nothing else in owl_proto
// touches the machine.
#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

/**
 * Seals data in place with AES-128-GCM: the nonce 12 bytes, the associated
 * data aad, the tag of 16 bytes written to tag. False if it could not.
 */
bool owl_port_seal(const uint8_t key[16], const uint8_t nonce[12], const uint8_t *aad, size_t aad_len,
                   uint8_t *data, size_t len, uint8_t tag[16]);

/** Opens data in place; false when the tag does not match (data is then garbage). */
bool owl_port_open(const uint8_t key[16], const uint8_t nonce[12], const uint8_t *aad, size_t aad_len,
                   uint8_t *data, size_t len, const uint8_t tag[16]);

/** HMAC-SHA256 of a then b under key. */
void owl_port_hmac(const uint8_t *key, size_t key_len, const uint8_t *a, size_t a_len,
                   const uint8_t *b, size_t b_len, uint8_t out[32]);

/** Random bytes good for keys and nonces. */
void owl_port_random(uint8_t *out, size_t len);
