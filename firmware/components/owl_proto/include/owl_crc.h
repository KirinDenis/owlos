// The protocol's checks (docs/PROTOCOL.md 1 and 9).
#pragma once

#include <stddef.h>
#include <stdint.h>

/**
 * CRC32 as zlib's crc32(): polynomial 0xEDB88320 reflected, start and final
 * xor 0xFFFFFFFF. Chained like zlib's: owl_crc32(owl_crc32(0, a), b) is the
 * CRC of a then b.
 */
uint32_t owl_crc32(uint32_t crc, const void *bytes, size_t n);

/** CRC-16/CCITT-FALSE (polynomial 0x1021, start 0xFFFF): the UART's frames. */
uint16_t owl_crc16(const void *bytes, size_t n);
