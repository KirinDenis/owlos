#include "owl_crc.h"

// Four bits at a time: a table of 16 words instead of 256, fast enough for a
// display's frame (a 20 KB frame is about 40,000 steps).
static const uint32_t Nibbles[16] = {
    0x00000000, 0x1DB71064, 0x3B6E20C8, 0x26D930AC, 0x76DC4190, 0x6B6B51F4, 0x4DB26158, 0x5005713C,
    0xEDB88320, 0xF00F9344, 0xD6D6A3E8, 0xCB61B38C, 0x9B64C2B0, 0x86D3D2D4, 0xA00AE278, 0xBDBDF21C,
};

uint32_t owl_crc32(uint32_t crc, const void *bytes, size_t n)
{
    const uint8_t *p = (const uint8_t *)bytes;
    crc = ~crc;
    for (size_t i = 0; i < n; i++) {
        crc ^= p[i];
        crc = (crc >> 4) ^ Nibbles[crc & 15];
        crc = (crc >> 4) ^ Nibbles[crc & 15];
    }
    return ~crc;
}

uint16_t owl_crc16(const void *bytes, size_t n)
{
    const uint8_t *p = (const uint8_t *)bytes;
    uint16_t crc = 0xFFFF;
    for (size_t i = 0; i < n; i++) {
        crc ^= (uint16_t)(p[i] << 8);
        for (int b = 0; b < 8; b++) {
            crc = (crc & 0x8000) ? (uint16_t)((crc << 1) ^ 0x1021) : (uint16_t)(crc << 1);
        }
    }
    return crc;
}
