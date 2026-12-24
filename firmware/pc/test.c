// owl_proto's checks that need no server: the known answers of CRC32,
// CRC-16, HKDF and AES-GCM, the setup line, the wiring, LZ4 and a frame read
// a byte at a time. Prints one line per failure and the count; exit 0 when
// all pass. BUILD.BAT runs it before the PC board.
#include <stdio.h>
#include <string.h>

#include "owl_crc.h"
#include "owl_frame.h"
#include "owl_port.h"
#include "owl_proto.h"
#include "owl_values.h"
#include "owl_wire.h"
#include "owl_wiring.h"

static int failed;
static int passed;

static void check(int ok, const char *what)
{
    if (ok) {
        passed++;
    } else {
        failed++;
        printf("FAIL %s\n", what);
    }
}

static void hex(const char *text, uint8_t *out, size_t n)
{
    for (size_t i = 0; i < n; i++) {
        unsigned v;
        sscanf(text + i * 2, "%2x", &v);
        out[i] = (uint8_t)v;
    }
}

static uint16_t got[64];
static size_t got_n;

static void take(void *ctx, const uint16_t *px, size_t n)
{
    (void)ctx;
    for (size_t i = 0; i < n && got_n < 64; i++) {
        got[got_n++] = px[i];
    }
}

int main(void)
{
    check(owl_crc32(0, "123456789", 9) == 0xCBF43926u, "crc32 of 123456789");
    check(owl_crc32(owl_crc32(0, "1234", 4), "56789", 5) == 0xCBF43926u, "crc32 chained");
    check(owl_crc16("123456789", 9) == 0x29B1, "crc16 of 123456789");

    // RFC 5869, test case 1: the first 32 bytes of its OKM
    uint8_t ikm[22];
    memset(ikm, 0x0b, sizeof ikm);
    uint8_t salt[13];
    for (int i = 0; i < 13; i++) {
        salt[i] = (uint8_t)i;
    }
    uint8_t okm[32];
    uint8_t want[32];
    char info[11];
    for (int i = 0; i < 10; i++) {
        info[i] = (char)(0xf0 + i);
    }
    info[10] = 0;
    owl_hkdf(ikm, sizeof ikm, salt, sizeof salt, info, okm, 32);
    hex("3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf", want, 32);
    check(memcmp(okm, want, 32) == 0, "hkdf rfc 5869 case 1");

    // The GCM paper's test case 2: a zero key, a zero nonce, 16 zero bytes
    uint8_t key[16] = { 0 };
    uint8_t nonce[12] = { 0 };
    uint8_t data[16] = { 0 };
    uint8_t tag[16];
    check(owl_port_seal(key, nonce, NULL, 0, data, 16, tag), "gcm seals");
    hex("0388dace60b6a392f328c2b971b2fe78", want, 16);
    check(memcmp(data, want, 16) == 0, "gcm case 2 cipher text");
    hex("ab6e47d42cec13bdf53a67b21257bddf", want, 16);
    check(memcmp(tag, want, 16) == 0, "gcm case 2 tag");
    check(owl_port_open(key, nonce, NULL, 0, data, 16, tag), "gcm opens");
    check(data[0] == 0 && data[15] == 0, "gcm opens to zeros");
    tag[3] ^= 1;
    check(!owl_port_open(key, nonce, NULL, 0, data, 16, tag), "gcm refuses a changed tag");

    // a packet sealed and opened again, its header read back
    uint8_t packet[OWL_MAX_PACKET];
    uint8_t body[3] = { 7, 8, 9 };
    size_t n = owl_seal(key, OWL_PING, 5, 42, OWL_F_RETRY, NULL, 0, body, 3, packet);
    owl_header h;
    check(n == OWL_HEADER + 3 + OWL_TAG, "a sealed packet's size");
    check(owl_header_read(packet, n, &h) && h.type == OWL_PING && h.session == 5 && h.seq == 42 && h.length == 3, "its header");
    uint8_t *opened;
    size_t opened_len;
    check(owl_open(key, packet, n, &h, &opened, &opened_len) && opened_len == 3 && opened[2] == 9, "opened again");
    packet[7] ^= 1;
    check(!owl_header_read(packet, n - 1, &h), "a short datagram is no packet");

    // the setup line
    owl_setup s;
    check(owl_setup_parse("owl1 owlos.example.com 8845 0193f1e2a0b1c2d3e4f5061728394a5b AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8\r\n", &s),
          "a setup line reads");
    check(strcmp(s.host, "owlos.example.com") == 0 && s.port == 8845, "its host and port");
    check(s.id[0] == 0x01 && s.id[1] == 0x93 && s.id[15] == 0x5b, "its id in text order");
    check(s.secret[0] == 0 && s.secret[1] == 1 && s.secret[31] == 31, "its secret");
    check(!owl_setup_parse("owl1 host 0 0193f1e2a0b1c2d3e4f5061728394a5b AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8", &s), "port 0 refused");
    check(!owl_setup_parse("owl2 host 1 0193f1e2a0b1c2d3e4f5061728394a5b AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8", &s), "another tag refused");
    check(!owl_setup_parse("owl1 host 1 0193f1e2a0b1c2d3e4f5061728394a5 AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8", &s), "a short id refused");

    // a wiring of one device, written as the server writes it, read back
    uint8_t wire[128];
    owl_w w;
    owl_w_init(&w, wire, sizeof wire);
    owl_w_u8(&w, 1);
    owl_w_u8(&w, 1);
    owl_w_str8(&w, "dht1");
    owl_w_str8(&w, "dht");
    owl_w_u8(&w, 0);
    owl_w_u8(&w, 1);
    owl_w_str8(&w, "data");
    owl_w_u8(&w, 32);
    owl_w_u8(&w, 1);
    owl_w_str8(&w, "model");
    owl_w_i32(&w, 11);
    static owl_wiring wiring;
    check(!w.bad && owl_wiring_decode(wire, w.len, &wiring), "a wiring reads");
    check(wiring.count == 1 && strcmp(wiring.devices[0].id, "dht1") == 0, "its device");
    check(owl_device_pin(&wiring.devices[0], "data") == 32 && owl_device_option(&wiring.devices[0], "model", 22) == 11, "its pin and option");
    check(!owl_wiring_decode(wire, w.len - 1, &wiring), "a cut wiring does not read");

    // LZ4: literals only, then a match that overlaps what it makes
    uint8_t out[16];
    const uint8_t lit[] = { 0x50, 'h', 'e', 'l', 'l', 'o' };
    check(owl_lz4_unpack(lit, sizeof lit, out, 5) && memcmp(out, "hello", 5) == 0, "lz4 literals");
    const uint8_t rep[] = { 0x35, 'a', 'b', 'c', 3, 0 };
    check(owl_lz4_unpack(rep, sizeof rep, out, 12) && memcmp(out, "abcabcabcabc", 12) == 0, "lz4 a match");
    const uint8_t far[] = { 0x35, 'a', 'b', 'c', 4, 0 };
    check(!owl_lz4_unpack(far, sizeof far, out, 12), "lz4 refuses a match before the start");

    // a frame of 2 colours and 4 pixels in one stored block, then one of 6 pixels LZ4, fed a byte at a time
    static uint8_t work[OWL_FRAME_WORK];
    owl_frame f;
    const uint8_t stored[] = { 0x03, 2, 0x00, 0x00, 0xFF, 0xFF, 1, 0, 4, 0x80, 0, 1, 1, 0 };
    got_n = 0;
    owl_frame_begin(&f, 4, work, take, NULL);
    for (size_t i = 0; i < sizeof stored; i++) {
        owl_frame_feed(&f, stored + i, 1);
    }
    check(owl_frame_end(&f) && got_n == 4 && got[0] == 0 && got[1] == 0xFFFF && got[3] == 0, "a stored frame");
    const uint8_t packed[] = { 0x03, 2, 0xF8, 0x00, 0x07, 0xE0, 1, 0, 5, 0, 0x20, 0, 1, 1, 0 };
    got_n = 0;
    owl_frame_begin(&f, 6, work, take, NULL);
    owl_frame_feed(&f, packed, sizeof packed);
    check(owl_frame_end(&f) && got_n == 6 && got[0] == 0xF800 && got[1] == 0x07E0 && got[5] == 0x07E0, "an lz4 frame");
    owl_frame_begin(&f, 5, work, take, NULL);
    owl_frame_feed(&f, packed, sizeof packed);
    check(!owl_frame_end(&f), "a frame of another size is refused");

    // a declaration's CRC: one entry, as the server counts it
    static owl_values values;
    owl_values_clear(&values);
    owl_values_add(&values, "dht1", 0, "temperature", OWL_FLOAT, false, "C");
    const uint8_t entry[] = { 4, 'd', 'h', 't', '1', 11, 't', 'e', 'm', 'p', 'e', 'r', 'a', 't', 'u', 'r', 'e', 2, 0, 1, 'C' };
    check(owl_values_declaration_crc(&values) == owl_crc32(0, entry, sizeof entry), "a declaration's crc");

    printf("owl_proto: %d passed, %d failed\n", passed, failed);
    return failed == 0 ? 0 : 1;
}
