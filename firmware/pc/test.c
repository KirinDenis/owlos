// owl_proto's checks that need no server: the known answers of CRC32,
// CRC-16, HKDF, AES-GCM, SHA-256 and a firmware's signature (P-256), the setup
// line, a signer, the wiring, LZ4, a frame read a byte at a time, a link's HELLO and plain ERRORs, and a session's wishes
// and clock (the server's side made by hand); and owl_built's: a screen built in, its settings, its
// picture from a node's values. Prints one line per failure and the count;
// exit 0 when all pass. BUILD.BAT runs it before the PC board.
#include <stdio.h>
#include <string.h>

#include "owl_built.h"
#include "owl_crc.h"
#include "owl_frame.h"
#include "owl_link.h"
#include "owl_node.h"
#include "owl_port.h"
#include "owl_proto.h"
#include "owl_values.h"
#include "owl_wire.h"
#include "owl_wiring.h"
#include "twin.h"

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


/* the controller's picture, widened from 5-6-5 as the server widens its own: to compare with the twin's */
static uint8_t *board_into;
static size_t board_at;

static void board_put(void *ctx, const uint16_t *px, size_t n)
{
    (void)ctx;
    for (size_t i = 0; i < n; i++, board_at++) {
        const unsigned r = ((unsigned)px[i] >> 11) & 0x1Fu;
        const unsigned g = ((unsigned)px[i] >> 5) & 0x3Fu;
        const unsigned b = (unsigned)px[i] & 0x1Fu;
        uint8_t *o = board_into + board_at * 4;
        o[0] = (uint8_t)((r << 3) | (r >> 2));
        o[1] = (uint8_t)((g << 2) | (g >> 4));
        o[2] = (uint8_t)((b << 3) | (b >> 2));
        o[3] = 255;
    }
}


/* the same, as a one-colour panel lights it: white or black */
static void board_lit_put(void *ctx, const uint16_t *px, size_t n)
{
    (void)ctx;
    for (size_t i = 0; i < n; i++, board_at++) {
        const uint8_t v = (uint8_t)(gfx_lit565(px[i]) ? 255 : 0);
        uint8_t *o = board_into + board_at * 4;
        o[0] = v;
        o[1] = v;
        o[2] = v;
        o[3] = 255;
    }
}

/* -- a link's HELLO, and the plain ERRORs that answer it ------------------------------------------------- */

static int hellos;
static char error_said[120];

static void hello_sent(void *ctx, const uint8_t *packet, size_t len)
{
    (void)ctx;
    owl_header h;
    if (owl_header_read(packet, len, &h) && h.type == OWL_HELLO) {
        hellos++;
    }
}

static void link_said(void *ctx, const char *what)
{
    (void)ctx;
    if (strncmp(what, "error ", 6) == 0) {
        snprintf(error_said, sizeof error_said, "%s", what);
    }
}

/* a plain ERROR as the server sends it outside a session: its code, a word and, answering a HELLO, that HELLO's nonce */
static size_t plain_error(uint8_t *out, uint8_t code, const char *word, const uint8_t *nonce)
{
    size_t words = strlen(word);
    size_t length = 2 + words + (nonce ? OWL_NONCE : 0);
    owl_put_u32(out, OWL_MAGIC);
    out[4] = OWL_ERROR;
    owl_put_u16(out + 5, 0);
    owl_put_u32(out + 7, 0);
    owl_put_u16(out + 11, (uint16_t)length);
    owl_put_u16(out + 13, OWL_F_PLAIN);
    out[OWL_HEADER] = code;
    out[OWL_HEADER + 1] = (uint8_t)words;
    memcpy(out + OWL_HEADER + 2, word, words);
    if (nonce) {
        memcpy(out + OWL_HEADER + 2 + words, nonce, OWL_NONCE);
    }
    return OWL_HEADER + length;
}

/* -- a link in a session: the server's side made by hand, sealed with the keys the link derives --------- */

static uint8_t sent[OWL_MAX_PACKET];               // the link's last packet
static size_t sent_len;
static int wished = -1;                            // the value a wish was carried out on; -1: none

static void session_sent(void *ctx, const uint8_t *packet, size_t len)
{
    (void)ctx;
    memcpy(sent, packet, len);
    sent_len = len;
}

static void session_wish(void *ctx, int value)
{
    (void)ctx;
    wished = value;
}

static uint8_t sent_type(void)
{
    owl_header h;
    return owl_header_read(sent, sent_len, &h) ? h.type : 0;
}

static uint32_t sent_seq(void)
{
    owl_header h;
    return owl_header_read(sent, sent_len, &h) ? h.seq : 0;
}

static uint8_t down_key[OWL_KEY];
static uint32_t server_seq = 1;

/* a sealed packet from the server, straight into the link */
static void from_server(owl_link *l, uint8_t type, const uint8_t *body, size_t len, uint64_t now)
{
    uint8_t packet[OWL_MAX_PACKET];
    size_t n = owl_seal(down_key, type, l->session, ++server_seq, 0, NULL, 0, body, len, packet);
    owl_link_packet(l, packet, n, now);
}

/* the ACK of one of the link's packets, with what it carries */
static void ack_seq(owl_link *l, uint32_t seq, const uint8_t *more, size_t more_len, uint64_t now)
{
    uint8_t body[64];
    owl_w w;
    owl_w_init(&w, body, sizeof body);
    owl_w_u32(&w, seq);
    owl_w_bytes(&w, more, more_len);
    from_server(l, OWL_ACK, body, w.len, now);
}

static void ack_sent(owl_link *l, const uint8_t *more, size_t more_len, uint64_t now)
{
    ack_seq(l, sent_seq(), more, more_len, now);
}

/* the seq the link's last packet, an ACK sealed with its key up, acknowledges; 0: not an ACK that opens */
static uint32_t acked_by_sent(const uint8_t up[OWL_KEY])
{
    owl_header h;
    uint8_t *body;
    size_t len;
    if (!owl_header_read(sent, sent_len, &h) || h.type != OWL_ACK || !owl_open(up, sent, sent_len, &h, &body, &len) || len < 4) {
        return 0;
    }
    return owl_get_u32(body);
}

/* the values of a wiring: a relay and enough numbers that a report takes more than one packet; fan first: another wiring */
static void wire_values(owl_values *t, bool fan_first)
{
    static const char *names[] = { "t1", "t2", "t3", "t4", "t5", "t6", "t7", "t8", "t9", "t10" };
    owl_values_clear(t);
    if (fan_first) {
        owl_values_add(t, "fan", 1, "on", OWL_BOOL, true, "");
    }
    owl_values_add(t, "relay", 0, "on", OWL_BOOL, true, "");
    for (int i = 0; i < 10; i++) {
        owl_values_add(t, "air", 2, names[i], OWL_FLOAT, false, "C");
    }
}

/* every part of the declaration ACKed, the link ticking on: true once it is declared */
static bool declare_all(owl_link *l, uint64_t now)
{
    for (int i = 0; i < 40 && !l->declared; i++) {
        owl_link_tick(l, now);
        if (sent_type() == OWL_DECLARE) {
            ack_sent(l, NULL, 0, now);
        }
    }
    return l->declared;
}

/* a session opened as the server opens one: WELCOME, session 7, the server's clock, ping and report every 10 s,
   declare; up: the key of what the link sends */
static void welcome(owl_link *s, uint8_t up[OWL_KEY], uint64_t now)
{
    uint8_t server_nonce[OWL_NONCE];
    memset(server_nonce, 0x5a, sizeof server_nonce);
    owl_key_link(s->secret, s->board_nonce, server_nonce, up, down_key);
    uint8_t body[32];
    owl_w w;
    owl_w_init(&w, body, sizeof body);
    owl_w_u64(&w, 1700000000000ull);
    owl_w_u16(&w, 10);
    owl_w_u16(&w, 10);
    owl_w_u32(&w, 0);
    owl_w_u8(&w, 1);
    uint8_t packet[OWL_MAX_PACKET];
    size_t n = owl_seal(down_key, OWL_WELCOME, 7, 1, 0, server_nonce, OWL_NONCE, body, w.len, packet);
    owl_link_packet(s, packet, n, now);
}

static void session_checks(void)
{
    static owl_link s;
    static owl_values vals;
    wire_values(&vals, false);
    owl_link_init(&s);
    s.chip = "esp32";
    s.firmware = "0.1.0";
    s.board = "test";
    s.values = &vals;
    s.mtu = 64;                                    // small packets: the report goes in parts
    s.hooks.send = session_sent;
    s.hooks.wish = session_wish;
    owl_link_start(&s, 1000);
    owl_link_tick(&s, 1000);

    uint8_t up[OWL_KEY];
    welcome(&s, up, 1100);
    owl_w w;
    check(s.stage == OWL_LINK_SESSION && s.server_ms == 1700000000000ull, "a WELCOME made by hand opens the session");
    check(declare_all(&s, 1200), "the link declares its values");
    const uint8_t relay_on[] = { 1, 0, 1 };            // a wish by the declared numbers: value 0 (the relay) on
    from_server(&s, OWL_SET, relay_on, sizeof relay_on, 1250);
    check(wished == 0 && vals.items[0].v.b, "a SET by the declared numbers is carried out");
    wished = -1;
    owl_values_set_bool(&vals, 0, false);

    owl_link_tick(&s, 1300);
    check(sent_type() == OWL_REPORT && s.report_from > 0, "a report that takes more than one packet");

    // a new wiring while the report goes: another value comes first, so number 0 is the fan now, not the relay
    wire_values(&vals, true);
    ack_sent(&s, relay_on, sizeof relay_on, 1400);     // with the wish the server still numbers by the values before
    check(wished == -1 && !vals.items[0].v.b, "a wish numbered by the values before the new wiring is not carried out");
    owl_link_tick(&s, 1400);
    check(sent_type() == OWL_DECLARE && s.report_from == -1, "the new values are declared before the rest of the report");
    uint32_t declaring = sent_seq();
    from_server(&s, OWL_SET, relay_on, sizeof relay_on, 1450);
    check(acked_by_sent(up) == server_seq && wished == -1 && !vals.items[0].v.b, "a SET by the old numbers is answered and not carried out");
    ack_seq(&s, declaring, NULL, 0, 1500);             // the DECLARE part that waited, then the rest
    check(declare_all(&s, 1500), "the new values are declared");
    const uint8_t fan_on[] = { 1, 0, 1 };              // by the new numbers: value 0 is the fan
    from_server(&s, OWL_SET, fan_on, sizeof fan_on, 1600);
    check(wished == 0 && vals.items[0].v.b, "a SET by the new numbers is carried out");

    // the clock: each PING's ACK says the server's
    owl_link_tick(&s, 1600 + 10000);
    uint8_t clock[8];
    owl_w_init(&w, clock, sizeof clock);
    owl_w_u64(&w, 1700000099000ull);
    check(sent_type() == OWL_PING, "a PING after its interval");
    ack_sent(&s, clock, sizeof clock, 11700);
    check(s.server_ms == 1700000099000ull && s.server_ms_at == 11700, "a PING's ACK sets the server's clock again");
}

/* the server's key of the tests' pepper 0..31 (FirmwareSignerTests) */
static const char VectorKey[] =
    "04e68ecc30a38c9d6b74ecc59c6a2a9da8fd2d56af8d46e1bedc2155b1209e21db2b7cca31926534dd3d28eae78aea5651eb82ca519079e36822fd4835022ead4b";

/* an app as the tests' board makes one (BoardClient.Image): the image's magic, esp_app_desc_t's at 32, the version at
   48, then bytes i * 31 + 7 from 80 on */
static void app_image(uint8_t *b, uint32_t size, const char *version)
{
    memset(b, 0, size);
    for (uint32_t i = 80; i < size; i++) {
        b[i] = (uint8_t)(i * 31 + 7);
    }
    b[0] = 0xE9;
    b[32] = 0x32;
    b[33] = 0x54;
    b[34] = 0xCD;
    b[35] = 0xAB;
    memcpy(b + 48, version, strlen(version));
}

/* a firmware slot that takes whatever comes: how many times its end was told, and the last time what */
static int fw_ends;
static bool fw_kept;

static bool fw_begin(void *ctx, uint32_t size)
{
    (void)ctx;
    (void)size;
    return true;
}

static bool fw_write(void *ctx, const uint8_t *bytes, size_t len)
{
    (void)ctx;
    (void)bytes;
    (void)len;
    return true;
}

static uint8_t fw_end(void *ctx, bool keep)
{
    (void)ctx;
    fw_ends++;
    fw_kept = keep;
    return keep ? OWL_DONE_KEPT : OWL_DONE_UNUSABLE;
}

/* the answer the link's last packet, an ACK sealed with its key up, carries after the seq; -1: none */
static int sent_answer(const uint8_t up[OWL_KEY])
{
    owl_header h;
    uint8_t *body;
    size_t len;
    if (!owl_header_read(sent, sent_len, &h) || h.type != OWL_ACK || !owl_open(up, sent, sent_len, &h, &body, &len) || len < 5) {
        return -1;
    }
    return body[4];
}

/* a firmware sent over the air as the server sends one (docs/PROTOCOL.md 12), in chunks of 50 bytes: its DONE's answer;
   -1 when its START was not answered "send" */
static int send_firmware(owl_link *s, const uint8_t up[OWL_KEY], uint8_t number, const uint8_t *image, uint32_t size,
                         const uint8_t key[OWL_PUBLIC_KEY], const uint8_t signature[OWL_SIGNATURE], uint64_t now)
{
    const uint16_t chunk = 50;
    const uint16_t chunks = (uint16_t)((size + chunk - 1) / chunk);
    uint8_t body[256];
    owl_w w;
    owl_w_init(&w, body, sizeof body);
    owl_w_u8(&w, number);
    owl_w_u8(&w, OWL_KIND_FIRMWARE);
    owl_w_u8(&w, 0);
    owl_w_u32(&w, size);
    owl_w_u32(&w, owl_crc32(0, image, size));
    owl_w_u16(&w, chunk);
    owl_w_u16(&w, chunks);
    owl_w_bytes(&w, key, OWL_PUBLIC_KEY);
    owl_w_bytes(&w, signature, OWL_SIGNATURE);
    from_server(s, OWL_START, body, w.len, now);
    if (sent_answer(up) != OWL_START_SEND) {
        return -1;
    }
    for (uint16_t i = 0; i < chunks; i++) {
        uint32_t at = (uint32_t)i * chunk;
        uint32_t len = size - at < chunk ? size - at : chunk;
        owl_w_init(&w, body, sizeof body);
        owl_w_u8(&w, number);
        owl_w_u16(&w, i);
        owl_w_bytes(&w, image + at, len);
        from_server(s, OWL_DATA, body, w.len, now);
    }
    owl_w_init(&w, body, sizeof body);
    owl_w_u8(&w, number);
    from_server(s, OWL_DONE, body, w.len, now);
    return sent_answer(up);
}

/* a firmware over the air on the link (docs/PROTOCOL.md 12): an app of 0.0.9 signed by .NET for the controller 0..15 -
   refused as older where 0.1.0 runs, kept where a build of 0.0.9 runs, refused as unsigned on another controller */
static void firmware_checks(void)
{
    static owl_link s;
    static owl_values vals;
    owl_values_clear(&vals);
    owl_link_init(&s);
    for (int i = 0; i < OWL_ID; i++) {
        s.id[i] = (uint8_t)i;
    }
    s.chip = "esp32";
    s.firmware = "0.1.0";
    s.board = "test";
    s.values = &vals;
    s.hooks.send = session_sent;
    s.hooks.firmware_begin = fw_begin;
    s.hooks.firmware_write = fw_write;
    s.hooks.firmware_end = fw_end;
    uint8_t key[OWL_PUBLIC_KEY];
    uint8_t signature[OWL_SIGNATURE];
    uint8_t digest[32];
    hex(VectorKey, key, OWL_PUBLIC_KEY);
    hex("f159bdf83076ab3dddba2b717f6f1b2061f06368f21410cb1d5d92b3984f72ffc0318d8e8ab9ec8abb8df4bb3edc7c1a2634e215aa6321bdabbc4b3683a46466",
        signature, OWL_SIGNATURE);
    owl_port_sha256(key, OWL_PUBLIC_KEY, digest);
    memcpy(s.signer, digest, OWL_SIGNER);             // its signer: the key's fingerprint
    owl_link_start(&s, 1000);
    owl_link_tick(&s, 1000);
    uint8_t up[OWL_KEY];
    welcome(&s, up, 1100);
    check(s.stage == OWL_LINK_SESSION, "a session for a firmware over the air");

    static uint8_t image[300];
    app_image(image, sizeof image, "0.0.9");
    uint8_t want[32];
    owl_port_sha256(image, sizeof image, digest);
    hex("902ff5184ae77f645c82c2afe34652e872b211caeeabe958cc8dd728b5e6e96c", want, 32);
    check(memcmp(digest, want, 32) == 0, "the app the server signed for the vector");
    check(send_firmware(&s, up, 1, image, sizeof image, key, signature, 1200) == OWL_DONE_OLDER && fw_ends == 1 && !fw_kept,
          "a firmware older than the one it runs is not taken: its slot is let go");
    s.firmware = "0.0.9+3fa2c1d09e8b";
    check(send_firmware(&s, up, 2, image, sizeof image, key, signature, 1300) == OWL_DONE_KEPT && fw_ends == 2 && fw_kept,
          "one no older than it runs, signed for it, is kept");
    s.id[0] ^= 1;
    check(send_firmware(&s, up, 3, image, sizeof image, key, signature, 1400) == OWL_DONE_UNSIGNED && fw_ends == 3 && !fw_kept,
          "signed for another controller, it is not taken");
    s.id[0] ^= 1;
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

    // SHA-256, FIPS 180-2's "abc": at once and in parts
    uint8_t digest[32];
    owl_port_sha256((const uint8_t *)"abc", 3, digest);
    hex("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", want, 32);
    check(memcmp(digest, want, 32) == 0, "sha-256 of abc");
    owl_port_sha256_begin();
    owl_port_sha256_add((const uint8_t *)"a", 1);
    owl_port_sha256_add((const uint8_t *)"bc", 2);
    owl_port_sha256_end(digest);
    check(memcmp(digest, want, 32) == 0, "sha-256 in parts");

    // a firmware's signature (docs/PROTOCOL.md 12): the key the server derives from the pepper 0..31 and its
    // signature of 1000 bytes (i * 7 + 3), made by .NET as the server makes them - the server's tests have
    // the same (FirmwareSignerTests)
    static uint8_t firmware[1000];
    for (int i = 0; i < 1000; i++) {
        firmware[i] = (uint8_t)(i * 7 + 3);
    }
    uint8_t signer_key[OWL_PUBLIC_KEY];
    uint8_t signature[OWL_SIGNATURE];
    hex(VectorKey, signer_key, OWL_PUBLIC_KEY);
    hex("b57aca9ad08f3a49cec02b09f380f8c9d4a963e331ad0d1e957e58ad3e3b8c8b7969bae410def0d68fa637ba6cc634a5faf9f0b5fb67a338af9aea7ad06f7647",
        signature, OWL_SIGNATURE);
    owl_port_sha256(firmware, sizeof firmware, digest);
    hex("1e9bc38cbf860b9ec31918b065f9b52476c549a782e0e7990bed8ce3868d2371", want, 32);
    check(memcmp(digest, want, 32) == 0, "a firmware's sha-256");
    check(owl_port_verify(signer_key, digest, signature), "a firmware's signature holds");
    firmware[500] ^= 1;
    owl_port_sha256(firmware, sizeof firmware, digest);
    check(!owl_port_verify(signer_key, digest, signature), "a firmware changed: its signature does not hold");
    firmware[500] ^= 1;
    owl_port_sha256(firmware, sizeof firmware, digest);
    signature[10] ^= 0x40;
    check(!owl_port_verify(signer_key, digest, signature), "a changed signature does not hold");
    signature[10] ^= 0x40;
    signer_key[40] ^= 1;
    check(!owl_port_verify(signer_key, digest, signature), "another key: the signature does not hold");
    signer_key[40] ^= 1;

    // what a firmware is signed as: for one controller, its id 0..15 here (FirmwareSignerTests has the same)
    uint8_t controller[OWL_ID];
    for (int i = 0; i < OWL_ID; i++) {
        controller[i] = (uint8_t)i;
    }
    uint8_t bound[32];
    owl_port_sha256(firmware, sizeof firmware, digest);
    owl_firmware_digest(controller, digest, bound);
    hex("cb4a9aaf503f3978e6b36572e0e1a8d9cd7d07aeaeeb7596efee6474e43a9b55", want, 32);
    check(memcmp(bound, want, 32) == 0, "a firmware's digest for its controller");

    // an older OWLOS by its numbers, as the server's FirmwareSignature.Older
    check(owl_version_older("0.0.9", "0.1.0") && owl_version_older("0.1.0+3fa2c1d09e8b", "0.1.1") && owl_version_older("0.9.0", "0.10.0"),
          "older by the numbers, not the letters");
    check(!owl_version_older("0.1.0+3fa2c1d09e8b", "0.1.0+0123456789ab") && !owl_version_older("0.1.0", "0.1.0-fake") &&
          !owl_version_older("0.2.0", "0.1.9") && !owl_version_older("1", "0.9.9") && !owl_version_older("owlos", "0.1.0") &&
          !owl_version_older("0.1.0", ""),
          "two builds of one OWLOS, a newer one, or no number: never older");
    uint8_t head[OWL_APP_HEAD];
    char named[33];
    app_image(head, sizeof head, "0.1.0+3fa2c1d09e8b");
    check(owl_app_version(head, named) && strcmp(named, "0.1.0+3fa2c1d09e8b") == 0, "the version an app's header names");
    head[33] ^= 1;
    check(!owl_app_version(head, named), "no app, no version");

    // its signer: the first 16 bytes of its key's SHA-256, as 22 characters of base64url
    uint8_t signer[OWL_SIGNER];
    owl_port_sha256(signer_key, OWL_PUBLIC_KEY, digest);
    hex("f3cbc3005f2d7485e84f3b82cffa1448", want, OWL_SIGNER);
    check(memcmp(digest, want, OWL_SIGNER) == 0, "a signer's fingerprint");
    check(owl_signer_parse("88vDAF8tdIXoTzuCz_oUSA", signer) && memcmp(signer, want, OWL_SIGNER) == 0, "a signer reads");
    char signer_text[23];
    owl_signer_text(signer, signer_text);
    check(strcmp(signer_text, "88vDAF8tdIXoTzuCz_oUSA") == 0, "a signer as text");
    check(!owl_signer_parse("88vDAF8tdIXoTzuCz_oUS", signer) && !owl_signer_parse("88vDAF8tdIXoTzuCz_oU+A", signer),
          "a signer that does not read");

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

    // a screen built in: a value and the clock on a grid of 2 by 2, its layout and its first settings - the
    // same bytes as the server's BuiltScreensTests, so the two read one another
    static uint8_t blob[18 + 77];
    hex("01036c636402020200000002010500010201", blob, 18);
    hex("0105b45987100e00000000000000000000100e000004486f6d650204526f6f6d0107636c696d6174650b74656d70657261"
        "74757265000000000000000000000000000000000000000000000000", blob + 18, 77);
    static owl_built_screen bs;
    check(owl_built_from(&bs, blob, sizeof blob), "a built screen reads");
    check(bs.key == 0x8759b405u && bs.settings_crc == 0xf176666du, "its key and its settings' crc");
    check(strcmp(bs.name, "Home") == 0, "its dashboard's name");
    check(strcmp(bs.device, "lcd") == 0 && bs.columns == 2 && bs.rows == 2 && bs.tile_n == 2, "its grid");
    check(bs.tiles[0].kind == OWL_TILE_VALUE && bs.tiles[1].kind == OWL_TILE_CLOCK && bs.tiles[1].y == 1 && bs.tiles[1].w == 2, "its tiles");
    check(strcmp(bs.tiles[0].title, "Room") == 0 && bs.tiles[0].source == OWL_SOURCE_OWN && strcmp(bs.tiles[0].device, "climate") == 0 &&
          strcmp(bs.tiles[0].name, "temperature") == 0 && bs.tiles[1].source == OWL_SOURCE_NONE, "its settings");
    check(owl_built_local(&bs, 0) == 3600 && owl_built_local(&bs, 61000) == 3661 && owl_built_offset(&bs, 0) == 3600,
          "its clock, an hour east of UTC");
    blob[19] ^= 1;
    check(owl_built_settings(&bs, blob + 18, 77) == OWL_DONE_UNUSABLE && strcmp(bs.tiles[0].title, "Room") == 0,
          "another layout's settings refused, its own kept");
    blob[19] ^= 1;
    check(owl_built_settings(&bs, blob + 18, 76) == OWL_DONE_UNUSABLE, "settings cut short refused");
    blob[0] = 2;
    check(!owl_built_from(&bs, blob, sizeof blob), "a layout of another version refused");
    blob[0] = 1;
    check(owl_built_from(&bs, blob, sizeof blob), "read again");

    // its picture from the node's own values: the temperature with its unit, the clock offline
    static owl_node node;
    memset(&node, 0, sizeof node);
    node.wiring.count = 2;
    strcpy(node.wiring.devices[0].id, "climate");
    strcpy(node.wiring.devices[0].driver, "bme280");
    strcpy(node.wiring.devices[1].id, "lcd");
    strcpy(node.wiring.devices[1].driver, "ili9341");
    owl_node_build(&node);
    owl_values_set_float(&node.values, owl_node_value(&node, 0, "temperature"), 21.34f);
    static owl_built_run run;
    run.screen = bs;
    check(owl_built_wire(&run, 1, &node) == 1 && run.place == 1 && run.itself && run.again, "its display in the wiring");
    int32_t ages[OWL_MAX_DEVICES] = { 5, 0 };
    static owl_built_frame frame;
    frame.picture.w = 320;
    frame.picture.h = 240;
    check(owl_built_due(&run, &node, ages, 0, false, &frame), "drawn at once");
    const owl_tile *t0 = &frame.picture.tiles[0];
    check(strcmp(t0->label, "Room") == 0 && strcmp(t0->value, "21.3") == 0 && strcmp(t0->unit, "\xC2\xB0" "C") == 0 && t0->look == OWL_LOOK_LIVE,
          "the temperature as the server writes it");
    check(frame.picture.link == OWL_LINK_OFFLINE && frame.picture.tiles[1].note[0] == 0 && frame.picture.local_now == 3600 &&
              frame.picture.has_offset && frame.picture.offset_s == 3600 && strcmp(frame.picture.name, "Home") == 0,
          "offline, said at the top: the clock goes on in its zone");
    run.signature = frame.signature;
    run.again = false;
    check(!owl_built_due(&run, &node, ages, 30000, false, &frame), "nothing changed: not drawn again");
    check(owl_built_due(&run, &node, ages, 60000, false, &frame), "the next minute: drawn again");
    run.signature = frame.signature;
    check(owl_built_due(&run, &node, ages, 60000, true, &frame) && frame.picture.link == OWL_LINK_ONLINE, "online again: drawn again");
    ages[0] = -1;
    check(owl_built_due(&run, &node, ages, 60000, false, &frame) && frame.picture.tiles[0].look == OWL_LOOK_PENDING &&
              strcmp(frame.picture.tiles[0].foot, "Starting.") == 0,
          "no reading yet: none shown, on its way");
    owl_values_set_text(&node.values, node.state[0], "no_answer");
    owl_built_due(&run, &node, ages, 60000, false, &frame);
    check(frame.picture.tiles[0].look == OWL_LOOK_MISSING && strcmp(frame.picture.tiles[0].foot, "It does not answer.") == 0,
          "no reading and no answer: none shown, and why");
    ages[0] = 200;
    owl_built_due(&run, &node, ages, 60000, true, &frame);
    check(frame.picture.tiles[0].look == OWL_LOOK_STALE && strcmp(frame.picture.tiles[0].note, "3 min ago") == 0 &&
          frame.picture.tiles[1].note[0] == 0, "a sensor that stopped: its last reading, dimmed, its age");
    owl_values_set_text(&node.values, node.state[0], "warming_up");
    ages[0] = 5;
    owl_built_due(&run, &node, ages, 60000, true, &frame);
    check(frame.picture.tiles[0].look == OWL_LOOK_PENDING && strcmp(frame.picture.tiles[0].value, "21.3") == 0 &&
              strcmp(frame.picture.tiles[0].foot, "Warming up.") == 0,
          "a sensor warming up: its number, not yet to be trusted");

    // a screen with other controllers' values on it, and what only the server knows for it: those values and the
    // histories (docs/PROTOCOL.md 8.2, 8.3) - the same bytes as the server's BuiltScreenTests
    static uint8_t news_blob[28 + 116];
    hex("01036c63640202040000000101010100010103000101010201010101", news_blob, 28);
    hex("0179e33be80000000000000000000000000000000004486f6d650404526f6f6d0107636c696d6174650b74656d706572617475726500"
        "000000000000000000034f75740200000000a0c10000204200000448616c6c0200000000000000000000000004476f6e650200000000"
        "0000000000000600", news_blob + 28, 116);
    static uint8_t values_bytes[69];
    hex("01b3046c1b030101020b74656d7065726174757265014300006040807ea860ba010000020003066d6f74696f6e000100000000000000"
        "000303000000000000000000000000", values_bytes, sizeof values_bytes);
    static uint8_t histories_bytes[77];
    hex("01b3046c1b0200008051010060006ddf60ba010000025e0000ac410000a8410000b0415f0000b0410000ac410000b44102018051010060"
        "006ddf60ba010000015f0000803e000000000000803f", histories_bytes, sizeof histories_bytes);
    static owl_built_run news_run;
    check(owl_built_from(&news_run.screen, news_blob, sizeof news_blob) && news_run.screen.settings_crc == 0x1b6c04b3u &&
              news_run.screen.tiles[1].source == OWL_SOURCE_OTHER && news_run.screen.tiles[3].hours == 6,
          "a screen of other controllers' values reads");
    check(owl_built_wire(&news_run, 1, &node) == 1 && news_run.place == 1, "it draws the display itself");
    const int64_t end = 1900000800000LL;                 // the histories' end, a whole step of 900 s
    owl_values_set_text(&node.values, node.state[0], "ok");
    owl_values_set_float(&node.values, owl_node_value(&node, 0, "temperature"), 22.7f);
    owl_built_due(&news_run, &node, ages, end, true, &frame);
    check(frame.picture.tiles[1].look == OWL_LOOK_PENDING && strcmp(frame.picture.tiles[1].foot, "Waiting for the server.") == 0 &&
              frame.picture.tiles[0].series_n == 0 && frame.picture.tiles[0].foot[0] == 0,
          "before the server sends them: the others wait, no history");
    check(owl_built_take_values(&news_run, values_bytes, sizeof values_bytes, end + 300000) == OWL_DONE_KEPT && news_run.again,
          "the other controllers' values kept, to be drawn");
    check(owl_built_take_histories(&news_run, histories_bytes, sizeof histories_bytes) == OWL_DONE_KEPT && news_run.news->point_n == 3,
          "the histories kept: three steps");
    owl_built_due(&news_run, &node, ages, end + 600000, true, &frame);
    const owl_tile *room = &frame.picture.tiles[0];
    const owl_tile *out_tile = &frame.picture.tiles[1];
    const owl_tile *hall = &frame.picture.tiles[2];
    const owl_tile *gone = &frame.picture.tiles[3];
    check(strcmp(room->value, "22.7") == 0 && room->look == OWL_LOOK_LIVE && strcmp(room->foot, "Day 21.0 to 22.7 \xC2\xB0" "C") == 0,
          "its own value's day from the server's history, with the value as it is now");
    check(room->series_n == 2 && room->span_s == 86400 && room->late_s == 600 && room->series[0].at == 85050 && room->series[1].avg == 22.0f,
          "its steps, ending ten minutes before now");
    check(strcmp(out_tile->value, "3.5") == 0 && out_tile->look == OWL_LOOK_STALE && strcmp(out_tile->note, "1 h ago") == 0 &&
              out_tile->has_number && out_tile->number == 3.5f && out_tile->min == -20.0f && out_tile->series_n == 0,
          "an offline controller's value: dimmed, with its age");
    check(strcmp(hall->value, "Motion") == 0 && hall->on == 1 && hall->look == OWL_LOOK_LIVE && hall->is_bool &&
              strcmp(hall->foot, "Motion 25 % of the day") == 0,
          "a bool of another controller's: its words by its name, its day's share");
    check(gone->look == OWL_LOOK_MISSING && strcmp(gone->foot, "Its controller is no longer here.") == 0 && gone->series_n == 0,
          "a controller no longer here: why");
    owl_built_due(&news_run, &node, ages, end + 600000, false, &frame);
    check(frame.picture.tiles[2].look == OWL_LOOK_STALE && strcmp(frame.picture.tiles[2].note, "5 min ago") == 0 &&
              frame.picture.tiles[0].look == OWL_LOOK_LIVE,
          "out of its session: the others dimmed, with the age of what it heard last; its own as it is");
    values_bytes[1] ^= 1;
    check(owl_built_take_values(&news_run, values_bytes, sizeof values_bytes, end) == OWL_DONE_UNUSABLE &&
              news_run.news->others[1].state == OWL_OTHER_OFFLINE,
          "values for other settings refused, the ones kept stay");
    values_bytes[1] ^= 1;
    check(owl_built_take_values(&news_run, values_bytes, sizeof values_bytes - 1, end) == OWL_DONE_UNUSABLE, "values cut short refused");
    histories_bytes[6] = 9;
    check(owl_built_take_histories(&news_run, histories_bytes, sizeof histories_bytes) == OWL_DONE_UNUSABLE &&
              news_run.news->histories[0].known,
          "a history of a tile the screen has not refused, the ones kept stay");
    histories_bytes[6] = 0;
    histories_bytes[22] = 96;
    check(owl_built_take_histories(&news_run, histories_bytes, sizeof histories_bytes) == OWL_DONE_UNUSABLE, "a step past its steps refused");
    histories_bytes[22] = 94;
    owl_built_forget(&news_run);
    owl_built_due(&news_run, &node, ages, end + 600000, true, &frame);
    check(news_run.news == NULL && frame.picture.tiles[1].look == OWL_LOOK_PENDING && frame.picture.tiles[0].series_n == 0,
          "forgotten: the others wait for the server again");

    // the panel's twin (firmware/twin, built for a web page): the same screen from the bytes the controller has -
    // its wiring, the screen, what the server sends for it - and its own values as the server heard them, drawn
    // pixel for pixel as the controller draws it, each 5-6-5 pixel widened as the server widens its own
    static uint8_t twin_wire[64];
    owl_w tw;
    owl_w_init(&tw, twin_wire, sizeof twin_wire);
    owl_w_u8(&tw, 1);
    owl_w_u8(&tw, 2);
    owl_w_str8(&tw, "climate");
    owl_w_str8(&tw, "bme280");
    owl_w_u8(&tw, 0);
    owl_w_u8(&tw, 0);
    owl_w_u8(&tw, 0);
    owl_w_str8(&tw, "lcd");
    owl_w_str8(&tw, "ili9341");
    owl_w_u8(&tw, 0);
    owl_w_u8(&tw, 0);
    owl_w_u8(&tw, 0);
    const double later = (double)(end + 600000);
    check(!tw.bad && twin_due(later, 1) == 0 && twin_draw() == NULL, "the twin: nothing to draw before its wiring and its screen");
    check(twin_wiring(twin_wire, (int)tw.len) == 1 && twin_screen(news_blob, (int)sizeof news_blob) == 1 && twin_due(later, 1) == 1,
          "the twin takes the controller's wiring and its screen");
    check(twin_value("climate", "temperature", "22.7", (double)(end - 5000)) == 1 && twin_value("climate", "state", "ok", (double)end) == 1 &&
              twin_value("climate", "nothing", "1", 0) == 0 && twin_value("garden", "temperature", "1", 0) == 0,
          "its own values as the server heard them; one it has not, refused");
    check(twin_values(values_bytes, (int)sizeof values_bytes, (double)(end + 300000)) == 1 &&
              twin_histories(histories_bytes, (int)sizeof histories_bytes) == 1 && twin_values(values_bytes, 3, 0) == 0,
          "what the server sent for the screen: its other values, its histories");
    check(twin_due(later, 1) == 1 && twin_width() == 320 && twin_height() == 240 && twin_round() == 0, "a picture at the display's size");
    const uint8_t *twin_rgba = twin_draw();
    check(twin_rgba != NULL && twin_due(later, 1) == 0, "drawn: the same picture is not drawn again");

    // the controller's own way to the same picture: its node from the same wiring, the same values, ages and news
    static owl_node twin_node;
    memset(&twin_node, 0, sizeof twin_node);
    check(owl_wiring_decode(twin_wire, tw.len, &twin_node.wiring), "the controller's wiring");
    owl_node_build(&twin_node);
    owl_values_set_float(&twin_node.values, owl_node_value(&twin_node, 0, "temperature"), 22.7f);
    owl_values_set_text(&twin_node.values, twin_node.state[0], "ok");
    static owl_built_run board_run;
    check(owl_built_from(&board_run.screen, news_blob, sizeof news_blob) && owl_built_wire(&board_run, 1, &twin_node) == 1 &&
              owl_built_take_values(&board_run, values_bytes, sizeof values_bytes, end + 300000) == OWL_DONE_KEPT &&
              owl_built_take_histories(&board_run, histories_bytes, sizeof histories_bytes) == OWL_DONE_KEPT,
          "the controller takes the same");
    const int32_t board_ages[OWL_MAX_DEVICES] = { 605, -1 };
    static owl_built_frame board_frame;
    board_frame.picture.w = 320;
    board_frame.picture.h = 240;
    static uint32_t board_work[320 * 16];
    static uint16_t board_out[320 * 16];
    static uint8_t board_rgba[320 * 240 * 4];
    board_at = 0;
    board_into = board_rgba;
    const bool board_due = owl_built_due(&board_run, &twin_node, board_ages, end + 600000, true, &board_frame);
    owl_built_draw(&board_frame.picture, board_work, board_out, 320 * 16, board_put, NULL);
    check(board_due && board_at == 320 * 240 && twin_rgba != NULL && memcmp(twin_rgba, board_rgba, sizeof board_rgba) == 0,
          "the twin's picture is the controller's, pixel for pixel");

    // where the panel's screen editor lays its marks: each cell of the grid, and each tile where the controller draws it
    static int16_t cells[2048];
    const int cells_n = twin_cells(cells, 2048);
    static owl_plan board_plan;
    owl_screen_plan(&board_frame.picture, &board_plan);
    const int grid = cells[0] * cells[1];
    bool cells_same = cells_n == 3 + grid * 4 + board_plan.tile_n * 8 && cells[2] == board_plan.tile_n;
    for (int i = 0; cells_same && i < board_plan.tile_n; i++) {
        const int16_t *t = &cells[3 + grid * 4 + i * 8];
        int16_t r[4];
        owl_screen_cell(&board_frame.picture, t[0], t[1], t[2], t[3], r);
        const int16_t *first = &cells[3 + (t[1] * cells[0] + t[0]) * 4];
        cells_same = t[4] == board_plan.x0[i] && t[5] == board_plan.y0[i] && t[6] == board_plan.x1[i] && t[7] == board_plan.y1[i] &&
                     r[0] == t[4] && r[1] == t[5] && r[2] == t[6] && r[3] == t[7] && first[0] == t[4] && first[1] == t[5];
    }
    check(cells_n > 0 && cells[0] == board_frame.picture.columns && cells[1] == board_frame.picture.rows && cells_same,
          "the twin says where each cell and each tile stands, as the controller draws them");
    check(twin_cells(cells, 8) == 0, "the cells: none into too small a room");
    owl_built_forget(&board_run);

    check(twin_value("climate", "temperature", "23.4", later) == 1 && twin_due(later, 1) == 1, "a value that changes: drawn again");
    twin_draw();
    check(twin_due(later, 0) == 1, "out of its session: drawn again (the top says OFFLINE)");
    twin_draw();
    twin_forget();
    check(twin_due(later, 0) == 1, "what the server sent, forgotten: drawn again");
    twin_draw();
    check(twin_screen(news_blob, 5) == 0 && twin_due(later, 1) == 0, "a screen that does not read: nothing to draw");

    // a one-colour display (an SSD1306): each pixel lit_n or dark, as the controller's driver lights it
    static uint8_t mono_wire[64];
    owl_w mw;
    owl_w_init(&mw, mono_wire, sizeof mono_wire);
    owl_w_u8(&mw, 1);
    owl_w_u8(&mw, 2);
    owl_w_str8(&mw, "climate");
    owl_w_str8(&mw, "bme280");
    owl_w_u8(&mw, 0);
    owl_w_u8(&mw, 0);
    owl_w_u8(&mw, 0);
    owl_w_str8(&mw, "lcd");
    owl_w_str8(&mw, "ssd1306");
    owl_w_u8(&mw, 0);
    owl_w_u8(&mw, 0);
    owl_w_u8(&mw, 0);
    check(!mw.bad && twin_wiring(mono_wire, (int)mw.len) == 1 && twin_screen(news_blob, (int)sizeof news_blob) == 1 &&
              twin_due(later, 1) == 1 && twin_width() == 128 && twin_height() == 64,
          "the twin of a one-colour display, 128 by 64");
    const uint8_t *mono = twin_draw();
    int lit_n = 0;
    int grey_n = 0;
    for (int i = 0; mono != NULL && i < 128 * 64; i++) {
        const uint8_t *p = mono + i * 4;
        lit_n += p[0] == 255 ? 1 : 0;
        grey_n += (p[0] != 0 && p[0] != 255) || p[1] != p[0] || p[2] != p[0] ? 1 : 0;
    }
    check(mono != NULL && lit_n > 0 && lit_n < 128 * 64 && grey_n == 0, "each of its pixels white or black");
    static owl_node mono_node;
    memset(&mono_node, 0, sizeof mono_node);
    check(owl_wiring_decode(mono_wire, mw.len, &mono_node.wiring), "the one-colour controller's wiring");
    owl_node_build(&mono_node);
    static owl_built_run mono_run;
    const int32_t no_ages[OWL_MAX_DEVICES] = { -1, -1 };
    static owl_built_frame mono_frame;
    mono_frame.picture.w = 128;
    mono_frame.picture.h = 64;
    mono_frame.picture.mono = true;
    board_at = 0;
    board_into = board_rgba;
    const bool mono_due = owl_built_from(&mono_run.screen, news_blob, sizeof news_blob) && owl_built_wire(&mono_run, 1, &mono_node) == 1 &&
                          owl_built_due(&mono_run, &mono_node, no_ages, end + 600000, true, &mono_frame);
    owl_built_draw(&mono_frame.picture, board_work, board_out, 320 * 16, board_lit_put, NULL);
    check(mono_due && board_at == 128 * 64 && mono != NULL && memcmp(mono, board_rgba, 128 * 64 * 4) == 0,
          "the one-colour twin is the controller's picture as its panel lights it, pixel for pixel");
    owl_built_forget(&mono_run);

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

    // a link: a plain ERROR is believed only with the nonce of its HELLO, and its HELLO count goes on when its WiFi comes back
    static owl_link link;
    static owl_values none;
    owl_values_clear(&none);
    owl_link_init(&link);
    link.chip = "esp32";
    link.firmware = "0.1.0";
    link.board = "test";
    link.values = &none;
    link.hooks.send = hello_sent;
    link.hooks.said = link_said;
    owl_link_start(&link, 1000);
    owl_link_tick(&link, 1000);
    check(hellos == 1 && link.stage == OWL_LINK_HELLO && link.hello_count == 1, "a link says HELLO");
    uint8_t error[OWL_HEADER + 2 + 16 + OWL_NONCE];
    uint8_t other[OWL_NONCE];
    memcpy(other, link.board_nonce, OWL_NONCE);
    other[0] ^= 1;
    size_t error_len = plain_error(error, OWL_E_REFUSED, "refused", NULL);
    owl_link_packet(&link, error, error_len, 1100);
    check(link.stage == OWL_LINK_HELLO && link.last_error == 0, "a plain ERROR without its HELLO's nonce is not believed");
    error_len = plain_error(error, OWL_E_REFUSED, "refused", other);
    owl_link_packet(&link, error, error_len, 1100);
    check(link.stage == OWL_LINK_HELLO && link.last_error == 0, "nor one with another HELLO's nonce");
    error_len = plain_error(error, OWL_E_REFUSED, "a\nline", link.board_nonce);
    owl_link_packet(&link, error, error_len, 1100);
    check(link.stage == OWL_LINK_WAIT && link.last_error == OWL_E_REFUSED, "one with its HELLO's nonce is: the link waits");
    check(strchr(error_said, '\n') == NULL && strstr(error_said, "a?line") != NULL, "the server's word goes to the log without its control signs");
    error_len = plain_error(error, OWL_E_NO_SESSION, "", NULL);
    owl_link_packet(&link, error, error_len, 1200);
    check(link.stage == OWL_LINK_HELLO && link.last_error == OWL_E_NO_SESSION, "no such session is believed as it is");
    owl_link_tick(&link, 1200);
    owl_link_start(&link, 2000);                     // the WiFi went and came back
    owl_link_tick(&link, 2000);
    check(hellos == 3 && link.hello_count == 3, "the HELLO count goes on when the WiFi comes back");

    // a session: wishes by the numbers of the values the server has, and the server's clock
    session_checks();
    firmware_checks();

    printf("owl_proto, owl_built: %d passed, %d failed\n", passed, failed);
    return failed == 0 ? 0 : 1;
}
