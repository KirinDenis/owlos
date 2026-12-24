// owl_proto's checks that need no server: the known answers of CRC32,
// CRC-16, HKDF, AES-GCM, SHA-256 and a firmware's signature (P-256), the setup
// line, a signer, the wiring, LZ4 and a frame read a byte at a time; and owl_built's: a screen built in, its settings, its
// picture from a node's values. Prints one line per failure and the count;
// exit 0 when all pass. BUILD.BAT runs it before the PC board.
#include <stdio.h>
#include <string.h>

#include "owl_built.h"
#include "owl_crc.h"
#include "owl_frame.h"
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
    hex("04e68ecc30a38c9d6b74ecc59c6a2a9da8fd2d56af8d46e1bedc2155b1209e21db2b7cca31926534dd3d28eae78aea5651eb82ca519079e36822fd4835022ead4b",
        signer_key, OWL_PUBLIC_KEY);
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

    printf("owl_proto, owl_built: %d passed, %d failed\n", passed, failed);
    return failed == 0 ? 0 : 1;
}
