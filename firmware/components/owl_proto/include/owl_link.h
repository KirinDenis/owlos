// A controller's side of the protocol (docs/PROTOCOL.md): HELLO until a
// WELCOME, then the session - DECLARE when asked, REPORT and PING on their
// clocks, SET and CONFIG carried out, a wiring, a display's frame or the
// settings of a screen it draws itself taken in by a transfer, and a firmware
// over the air its signer signed (docs/PROTOCOL.md 12). The C twin of server/tests/FakeBoard's BoardClient: the same
// steps in the same order.
//
// One owner: the caller gives it every datagram (owl_link_packet) and calls
// owl_link_tick often (every 10-20 ms), both from one task. It sends through
// a hook and tells what happened through hooks; it never waits.
#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#include "owl_frame.h"
#include "owl_proto.h"
#include "owl_values.h"

#define OWL_MAX_DISPLAYS 4

/** The controller's health, for its PING (docs/PROTOCOL.md 5, PING). */
typedef struct {
    uint32_t uptime;
    uint32_t heap;
    uint32_t heap_min;
    int8_t rssi;
    uint8_t channel;
    uint8_t ip[4];
    char ssid[33];
    uint8_t bssid[6];
    int16_t temp;               // tenths of a degree; -32768: none
} owl_health;

typedef struct {
    void *ctx;
    /** A packet to the server. */
    void (*send)(void *ctx, const uint8_t *packet, size_t len);
    void (*health)(void *ctx, owl_health *h);
    /** The server set this writable value: the driver carries it out. */
    void (*wish)(void *ctx, int value);
    /** A whole wiring came: OWL_DONE_KEPT once it is kept, else OWL_DONE_UNUSABLE. */
    uint8_t (*wiring)(void *ctx, const uint8_t *bytes, size_t len, uint32_t crc);
    /** A frame for this device begins: false when it is not a display; else its pixels. */
    bool (*frame_begin)(void *ctx, uint8_t device, uint32_t *pixels);
    void (*frame_pixels)(void *ctx, uint8_t device, const uint16_t *px, size_t n);
    void (*frame_end)(void *ctx, uint8_t device, bool kept);
    /** The settings of a screen this display draws itself came whole: OWL_DONE_KEPT once they are kept, else OWL_DONE_UNUSABLE. */
    uint8_t (*screen)(void *ctx, uint8_t device, const uint8_t *bytes, size_t len, uint32_t crc);
    /** Its other controllers' values, its histories (docs/PROTOCOL.md 8.2, 8.3): as screen. NULL: a firmware with no screen of its own. */
    uint8_t (*screen_values)(void *ctx, uint8_t device, const uint8_t *bytes, size_t len);
    uint8_t (*screen_histories)(void *ctx, uint8_t device, const uint8_t *bytes, size_t len);
    /**
     * A firmware over the air (docs/PROTOCOL.md 12) begins: true when the slot it does not run from has
     * room for size bytes, and is ready for them. NULL: a firmware that takes none.
     */
    bool (*firmware_begin)(void *ctx, uint32_t size);
    /** Its next bytes, in order: false when the slot would not take them. */
    bool (*firmware_write)(void *ctx, const uint8_t *bytes, size_t len);
    /**
     * Its end. keep - the bytes are whole, its signature holds and it is no older than the one it runs: the slot is set to start next,
     * OWL_DONE_KEPT once it is, else OWL_DONE_UNUSABLE (not an app for this chip). !keep: the slot is let go.
     */
    uint8_t (*firmware_end)(void *ctx, bool keep);
    /** CONFIG with RESTART, once its ACK is sent; a firmware kept, a little after its ACK. */
    void (*restart)(void *ctx);
    /** Something happened, in a few words, for the log. */
    void (*said)(void *ctx, const char *what);
} owl_hooks;

typedef enum {
    OWL_LINK_OFF,               // no setup line
    OWL_LINK_HELLO,             // saying HELLO, no answer yet
    OWL_LINK_SESSION,           // online
    OWL_LINK_WAIT,              // the server said no (ERROR 1, 2, 3, 6): trying again later
} owl_stage;

typedef struct {
    // who it is
    uint8_t id[OWL_ID];
    uint8_t secret[OWL_SECRET];
    const char *chip;
    const char *firmware;
    const char *board;
    uint8_t mac[6];
    uint8_t signer[OWL_SIGNER];  // the fingerprint of the key whose firmware it takes over the air; zeros: none
    uint32_t boot;
    uint8_t reset;
    uint16_t mtu;
    uint32_t wiring_crc;        // of the wiring it runs, as HELLO says it; 0: none (an empty wiring too)
    uint32_t wiring_bytes_crc;  // the CRC32 of that wiring's bytes, empty or not; 0: none kept
    // the displays its firmware draws itself, as HELLO names them: each one's device id and layout key
    int built_count;
    const char *built_device[OWL_MAX_DISPLAYS];
    uint32_t built_key[OWL_MAX_DISPLAYS];
    owl_values *values;
    owl_hooks hooks;

    owl_stage stage;
    uint8_t last_error;
    uint64_t wait_until;

    uint32_t hello_count;
    int hello_sends;
    uint64_t hello_due;
    uint8_t board_nonce[OWL_NONCE];
    uint32_t hello_declaration;

    uint16_t session;
    uint8_t up[OWL_KEY];
    uint8_t down[OWL_KEY];
    uint32_t seq;
    uint32_t replay_high;
    uint64_t replay_seen;

    bool declared;              // the server has the declaration of declared_version
    uint32_t declared_version;
    uint32_t declaring_version;
    int declare_part;           // the next DECLARE part to send; -1: none
    int report_from;            // the next value of a report too big for one packet; -1: none
    uint32_t ping_ms;
    uint32_t report_ms;
    uint64_t next_ping;
    uint64_t next_report;
    uint64_t last_report;
    bool reported;              // a report went in this session
    uint64_t server_ms;         // the server's clock (Unix ms) as its WELCOME, then each PING's ACK, said it
    uint64_t server_ms_at;      // ... at this now

    // the one message waiting for its ACK
    uint8_t out_type;           // 0: none
    uint8_t out_last;           // the last part of a declaration
    uint16_t out_flags;
    uint16_t out_len;
    uint8_t out_body[OWL_MAX_BODY];
    uint32_t out_seqs[4];
    int out_sends;
    uint64_t out_due;

    // a transfer coming in
    bool tr_on;
    uint8_t tr_number;
    uint8_t tr_kind;
    uint8_t tr_device;
    uint32_t tr_size;
    uint32_t tr_crc;
    uint16_t tr_chunk;
    uint16_t tr_chunks;
    uint16_t tr_next;
    uint32_t tr_filled;
    uint32_t tr_running;
    bool tr_good;               // a frame that reads, a firmware the slot takes
    uint8_t *tr_bytes;          // a wiring's or a screen's bytes, or a frame's work memory; a firmware's go to its slot
    uint8_t tr_key[OWL_PUBLIC_KEY];         // a firmware's: the key its START names, and its signature
    uint8_t tr_signature[OWL_SIGNATURE];
    uint8_t tr_head[OWL_APP_HEAD];          // a firmware's first bytes: the version its app header names
    owl_frame frame;
    bool done_on;
    uint8_t done_transfer;
    uint8_t done_result;
    uint64_t restart_due;       // a firmware kept: the restart into it, once a DONE sent again has its answer too; 0: none

    // what each display shows: the CRC32 of its frame, or of the settings of the screen it draws itself
    int display_count;
    uint8_t display_device[OWL_MAX_DISPLAYS];
    uint32_t display_crc[OWL_MAX_DISPLAYS];

    uint8_t packet[OWL_MAX_PACKET];

    // counts, for the log and the tests
    uint32_t welcomes;
    uint32_t declares;
    uint32_t reports;
    uint32_t pings;
    uint32_t wishes;
    uint32_t retries;
    uint32_t wirings;
    uint32_t frames;
    uint32_t screens;
    uint32_t firmwares;
} owl_link;

/** A link that has said nothing yet; then fill who it is and its hooks, and call owl_link_start. */
void owl_link_init(owl_link *l);

/** HELLO from now on. The HELLO count goes on from where it was: it starts at 0 only with the boot (owl_link_init). */
void owl_link_start(owl_link *l, uint64_t now);

/** A datagram from the server (opened in place). */
void owl_link_packet(owl_link *l, uint8_t *datagram, size_t n, uint64_t now);

/** Its clocks: HELLO, sends again, PING, REPORT. */
void owl_link_tick(owl_link *l, uint64_t now);

/** The displays of the wiring it runs, by their places in it: none shows a frame yet. */
void owl_link_displays(owl_link *l, const uint8_t *devices, int count);

/** What a display shows now, as its PING says it: a screen it draws itself, by the CRC32 of the settings it runs. */
void owl_link_display_shows(owl_link *l, uint8_t device, uint32_t crc);

/** Leaving: a PING with BYE, so the server ends the link at once. */
void owl_link_bye(owl_link *l, uint64_t now);

/** The stage in a word: "off", "hello", "online", "wait". */
const char *owl_link_stage_word(const owl_link *l);

/** The last ERROR in a few words for a person; "" when none. */
const char *owl_link_error_words(uint8_t code);
