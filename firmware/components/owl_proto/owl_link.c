#include "owl_link.h"

#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "owl_crc.h"
#include "owl_port.h"
#include "owl_wire.h"
#include "owl_wiring.h"

/** No WELCOME in four HELLOs: this long more before the next round. */
#define HELLO_PAUSE_MS 5000u
/** Reports at most this often, however often the values change. */
#define REPORT_GAP_MS 1000u
/** How long it waits before it says HELLO again after the server said no (the table of ERROR). */
#define WAIT_UNKNOWN_MS (3u * 60u * 1000u)
#define WAIT_WRONG_KEY_MS (10u * 60u * 1000u)
#define WAIT_REFUSED_MS (60u * 60u * 1000u)
#define WAIT_VERSION_MS (60u * 60u * 1000u)
#define BUSY_PAUSE_MS (60u * 1000u)
/** A firmware kept: it restarts into it this long after the ACK, so a DONE sent again gets its answer too. */
#define FIRMWARE_RESTART_MS 2000u
#define REPLAY_WIDTH 64u

static void say(owl_link *l, const char *format, ...)
{
    if (!l->hooks.said) {
        return;
    }
    char line[120];
    va_list args;
    va_start(args, format);
    vsnprintf(line, sizeof line, format, args);
    va_end(args);
    l->hooks.said(l->hooks.ctx, line);
}

static size_t max_body(const owl_link *l)
{
    size_t mtu = l->mtu > 0 && l->mtu < OWL_MAX_PACKET ? l->mtu : OWL_MAX_PACKET;
    return mtu - OWL_HEADER - OWL_TAG;
}

static bool replay_fresh(const owl_link *l, uint32_t seq)
{
    if (seq == 0) {
        return false;
    }
    if (seq > l->replay_high) {
        return true;
    }
    uint32_t back = l->replay_high - seq;
    if (back >= REPLAY_WIDTH) {
        return false;
    }
    return (l->replay_seen & (1ull << back)) == 0;
}

static void replay_mark(owl_link *l, uint32_t seq)
{
    if (seq > l->replay_high) {
        uint32_t shift = seq - l->replay_high;
        l->replay_seen = shift >= REPLAY_WIDTH ? 0 : l->replay_seen << shift;
        l->replay_seen |= 1;
        l->replay_high = seq;
        return;
    }
    l->replay_seen |= 1ull << (l->replay_high - seq);
}

static void transfer_cancel(owl_link *l)
{
    if (l->tr_on && l->tr_kind == OWL_KIND_FRAME && l->hooks.frame_end) {
        l->hooks.frame_end(l->hooks.ctx, l->tr_device, false);
    }
    if (l->tr_on && l->tr_kind == OWL_KIND_FIRMWARE) {
        uint8_t digest[32];
        owl_port_sha256_end(digest);        // the hash in parts is free for the next one
        l->hooks.firmware_end(l->hooks.ctx, false);
    }
    free(l->tr_bytes);
    l->tr_bytes = NULL;
    l->tr_on = false;
}

static void start_hello(owl_link *l, uint64_t now)
{
    transfer_cancel(l);
    l->stage = OWL_LINK_HELLO;
    l->session = 0;
    memset(l->up, 0, sizeof l->up);
    memset(l->down, 0, sizeof l->down);
    l->out_type = 0;
    l->declare_part = -1;
    l->report_from = -1;
    l->done_on = false;
    l->declared = false;
    l->hello_sends = 0;
    l->hello_due = now;
}

static void wait_for(owl_link *l, uint64_t now, uint32_t ms)
{
    start_hello(l, now);
    l->stage = OWL_LINK_WAIT;
    l->wait_until = now + ms;
}

void owl_link_init(owl_link *l)
{
    memset(l, 0, sizeof *l);
    l->mtu = OWL_MAX_PACKET;
    l->ping_ms = 20000;
    l->report_ms = 10000;
    l->declare_part = -1;
    l->report_from = -1;
    l->stage = OWL_LINK_OFF;
    l->chip = "";
    l->firmware = "";
    l->board = "";
}

void owl_link_start(owl_link *l, uint64_t now)
{
    // hello_count goes on: the server takes a HELLO only with a count past the last one of this boot (docs/PROTOCOL.md 4),
    // so one set back to 0 by a WiFi that came back would be refused until it caught up again
    start_hello(l, now);
}

static uint32_t send_sealed(owl_link *l, uint8_t type, uint16_t flags, const uint8_t *body, size_t len)
{
    uint32_t seq = ++l->seq;
    size_t n = owl_seal(l->up, type, l->session, seq, flags, NULL, 0, body, len, l->packet);
    if (n > 0) {
        l->hooks.send(l->hooks.ctx, l->packet, n);
    }
    return seq;
}

static void send_ack(owl_link *l, uint32_t acked, const uint8_t *more, size_t more_len)
{
    uint8_t body[16];
    owl_put_u32(body, acked);
    memcpy(body + 4, more, more_len);
    send_sealed(l, OWL_ACK, 0, body, 4 + more_len);
}

static void send_out(owl_link *l, uint64_t now)
{
    uint16_t flags = (uint16_t)(l->out_flags | (l->out_sends > 0 ? OWL_F_RETRY : 0));
    uint32_t seq = send_sealed(l, l->out_type, flags, l->out_body, l->out_len);
    if (l->out_sends < 4) {
        l->out_seqs[l->out_sends++] = seq;
    }
    l->out_due = now + owl_waits[l->out_sends - 1];
}

static void put(owl_link *l, uint8_t type, size_t len, bool last, uint64_t now)
{
    l->out_type = type;
    l->out_len = (uint16_t)len;
    l->out_flags = 0;
    l->out_last = last ? 1 : 0;
    l->out_sends = 0;
    send_out(l, now);
}

/** No signer: what the HELLO of a firmware that takes none over the air says (docs/PROTOCOL.md 12). */
static const uint8_t NO_SIGNER[OWL_SIGNER] = {0};

/** Whether it takes any firmware over the air: it has a slot to write, and a signer. */
static bool takes_any_firmware(const owl_link *l)
{
    return l->hooks.firmware_begin != NULL && memcmp(l->signer, NO_SIGNER, OWL_SIGNER) != 0;
}

static void send_hello(owl_link *l, uint64_t now)
{
    owl_port_random(l->board_nonce, OWL_NONCE);
    l->hello_count++;
    l->hello_declaration = owl_values_declaration_crc(l->values);

    uint8_t body[320];
    owl_w w;
    owl_w_init(&w, body, sizeof body);
    owl_w_u32(&w, l->boot);
    owl_w_u32(&w, l->hello_count);
    owl_w_str8(&w, l->chip);
    owl_w_str8(&w, l->firmware);
    owl_w_str8(&w, l->board);
    owl_w_bytes(&w, l->mac, 6);
    owl_w_u8(&w, l->reset);
    owl_w_u32(&w, l->wiring_crc);
    owl_w_u32(&w, l->hello_declaration);
    owl_w_u16(&w, (uint16_t)(max_body(l) + OWL_HEADER + OWL_TAG));
    // the screens it draws itself (docs/PROTOCOL.md 8), none for a firmware built with none
    int count = l->built_count > OWL_MAX_DISPLAYS ? OWL_MAX_DISPLAYS : l->built_count;
    owl_w_u8(&w, (uint8_t)count);
    for (int i = 0; i < count; i++) {
        owl_w_str8(&w, l->built_device[i]);
        owl_w_u32(&w, l->built_key[i]);
    }
    // whose firmware it takes over the air (docs/PROTOCOL.md 12): zeros from a firmware that takes none
    owl_w_bytes(&w, takes_any_firmware(l) ? l->signer : NO_SIGNER, OWL_SIGNER);

    uint8_t prefix[OWL_HELLO_PREFIX];
    prefix[0] = OWL_VERSION;
    memcpy(prefix + 1, l->id, OWL_ID);
    memcpy(prefix + 1 + OWL_ID, l->board_nonce, OWL_NONCE);

    uint8_t key[OWL_KEY];
    owl_key_hello(l->secret, l->board_nonce, key);
    if (!w.bad) {
        size_t n = owl_seal(key, OWL_HELLO, 0, 0, 0, prefix, sizeof prefix, body, w.len, l->packet);
        if (n > 0) {
            l->hooks.send(l->hooks.ctx, l->packet, n);
        }
    }
    memset(key, 0, sizeof key);

    l->hello_sends++;
    if (l->hello_sends < 4) {
        l->hello_due = now + owl_waits[l->hello_sends - 1];
    } else {
        l->hello_due = now + owl_waits[3] + HELLO_PAUSE_MS;
        l->hello_sends = 0;
    }
}

static void queue_declare(owl_link *l)
{
    l->declaring_version = l->values->version;
    l->declare_part = 0;
    l->declared = false;
}

/** The parts a declaration splits into, and where part k begins and ends. */
static int declare_split(const owl_link *l, int k, int *from, int *to)
{
    size_t limit = max_body(l);
    int parts = 1;
    int start = 0;
    int in_group = 0;
    size_t size = 3;
    *from = 0;
    *to = 0;
    for (int i = 0; i < l->values->count; i++) {
        size_t one = owl_value_declare_size(&l->values->items[i]);
        if (in_group > 0 && (size + one > limit || in_group == 255)) {
            if (parts - 1 == k) {
                *from = start;
                *to = i;
            }
            parts++;
            start = i;
            in_group = 0;
            size = 3;
        }
        in_group++;
        size += one;
    }
    if (parts - 1 == k) {
        *from = start;
        *to = l->values->count;
    }
    return parts;
}

static void put_declare_part(owl_link *l, uint64_t now)
{
    if (l->values->version != l->declaring_version) {
        // the values changed between two parts: the whole declaration again
        l->declaring_version = l->values->version;
        l->declare_part = 0;
    }
    int k = l->declare_part;
    int from;
    int to;
    int parts = declare_split(l, k, &from, &to);
    owl_w w;
    owl_w_init(&w, l->out_body, max_body(l));
    owl_w_u8(&w, (uint8_t)k);
    owl_w_u8(&w, (uint8_t)parts);
    owl_w_u8(&w, (uint8_t)(to - from));
    for (int i = from; i < to; i++) {
        const owl_value *v = &l->values->items[i];
        owl_w_str8(&w, v->device);
        owl_w_str8(&w, v->name);
        owl_w_u8(&w, v->type);
        owl_w_u8(&w, v->writable);
        owl_w_str8(&w, v->unit);
    }
    bool last = k == parts - 1;
    l->declare_part = last ? -1 : k + 1;
    if (w.bad) {
        say(l, "a declaration that does not fit");
        l->declare_part = -1;
        return;
    }
    put(l, OWL_DECLARE, w.len, last, now);
}

static void write_value(owl_w *w, const owl_value *v)
{
    switch (v->type) {
    case OWL_INT:
        owl_w_i32(w, v->v.i);
        break;
    case OWL_FLOAT:
        owl_w_f32(w, v->v.f);
        break;
    case OWL_BOOL:
        owl_w_u8(w, v->v.b ? 1 : 0);
        break;
    default:
        owl_w_str8(w, v->text);
        break;
    }
}

static void put_report(owl_link *l, uint64_t now, int from)
{
    size_t limit = max_body(l);
    owl_w w;
    owl_w_init(&w, l->out_body, limit);
    owl_w_u8(&w, 0);
    int count = 0;
    int i = from;
    size_t size = 1;
    for (; i < l->values->count; i++) {
        const owl_value *v = &l->values->items[i];
        size_t one = 1 + owl_value_wire_size(v);
        if (count > 0 && (size + one > limit || count == 255)) {
            break;
        }
        owl_w_u8(&w, (uint8_t)i);
        write_value(&w, v);
        size += one;
        count++;
    }
    l->out_body[0] = (uint8_t)count;
    if (from == 0) {
        owl_values_clear_changed(l->values);
        l->reported = true;
        l->last_report = now;
        l->next_report = now + l->report_ms;
    }
    l->report_from = i < l->values->count ? i : -1;
    put(l, OWL_REPORT, w.len, false, now);
}

static void write_ping(owl_link *l, owl_w *w)
{
    owl_health h;
    memset(&h, 0, sizeof h);
    h.temp = -32768;
    if (l->hooks.health) {
        l->hooks.health(l->hooks.ctx, &h);
    }
    owl_w_u32(w, h.uptime);
    owl_w_u32(w, h.heap);
    owl_w_u32(w, h.heap_min);
    owl_w_i8(w, h.rssi);
    owl_w_u8(w, h.channel);
    owl_w_bytes(w, h.ip, 4);
    h.ssid[32] = 0;
    owl_w_str8(w, h.ssid);
    owl_w_bytes(w, h.bssid, 6);
    owl_w_i16(w, h.temp);
    owl_w_u8(w, (uint8_t)l->display_count);
    for (int i = 0; i < l->display_count; i++) {
        owl_w_u8(w, l->display_device[i]);
        owl_w_u32(w, l->display_crc[i]);
    }
}

void owl_link_tick(owl_link *l, uint64_t now)
{
    if (l->stage == OWL_LINK_OFF) {
        return;
    }
    if (l->restart_due != 0 && now >= l->restart_due) {
        l->restart_due = 0;
        say(l, "restart into the new firmware");
        if (l->hooks.restart) {
            l->hooks.restart(l->hooks.ctx);
        }
        return;
    }
    if (l->stage == OWL_LINK_WAIT) {
        if (now >= l->wait_until) {
            start_hello(l, now);
        }
        return;
    }
    if (l->stage == OWL_LINK_HELLO) {
        if (now >= l->hello_due) {
            send_hello(l, now);
        }
        return;
    }

    if (l->out_type != 0 && l->out_sends >= 4 && now >= l->out_due) {
        // four sends and no ACK: the way to the server is gone - HELLO again
        say(l, "lost the server");
        start_hello(l, now);
        return;
    }
    if (l->out_type != 0 && l->out_sends < 4 && now >= l->out_due) {
        l->retries++;
        send_out(l, now);
    }
    if (l->out_type != 0) {
        return;
    }
    if (l->declare_part >= 0) {
        put_declare_part(l, now);
        return;
    }
    if (l->declared && l->values->version != l->declared_version) {
        // the values changed (a new wiring): declared again before any report, and the rest of a report going is
        // let go - numbered by the new values, the server would take them for the old ones. Every value is
        // reported once the declaration is in.
        l->report_from = -1;
        queue_declare(l);
        put_declare_part(l, now);
        return;
    }
    if (l->report_from >= 0) {
        put_report(l, now, l->report_from);
        return;
    }
    if (!l->declared) {
        return;
    }
    if (now >= l->next_ping) {
        owl_w w;
        owl_w_init(&w, l->out_body, max_body(l));
        write_ping(l, &w);
        l->next_ping = now + l->ping_ms;
        if (!w.bad) {
            put(l, OWL_PING, w.len, false, now);
        }
        return;
    }
    bool gap = !l->reported || now - l->last_report >= REPORT_GAP_MS;
    if ((owl_values_changed(l->values) && gap) || now >= l->next_report) {
        put_report(l, now, 0);
    }
}

static void on_welcome(owl_link *l, uint8_t *d, size_t n, const owl_header *h, uint64_t now)
{
    if (h->session == 0 || n < OWL_HEADER + OWL_WELCOME_PREFIX + OWL_TAG) {
        return;
    }
    uint8_t up[OWL_KEY];
    uint8_t down[OWL_KEY];
    owl_key_link(l->secret, l->board_nonce, d + OWL_HEADER, up, down);
    uint8_t *body;
    size_t len;
    if (!owl_open(down, d, n, h, &body, &len)) {
        return;                             // a WELCOME to an earlier HELLO: the answer to the last one comes
    }
    owl_r r;
    owl_r_init(&r, body, len);
    uint64_t time = owl_r_u64(&r);
    uint16_t ping = owl_r_u16(&r);
    uint16_t report = owl_r_u16(&r);
    uint32_t wiring = owl_r_u32(&r);
    uint8_t declare = owl_r_u8(&r);
    if (r.bad) {
        return;
    }

    memcpy(l->up, up, OWL_KEY);
    memcpy(l->down, down, OWL_KEY);
    l->session = h->session;
    l->replay_high = 0;
    l->replay_seen = 0;
    replay_mark(l, h->seq);
    l->seq = 0;
    l->stage = OWL_LINK_SESSION;
    l->welcomes++;
    l->last_error = 0;
    l->server_ms = time;
    l->server_ms_at = now;
    if (ping > 0) {
        l->ping_ms = ping * 1000u;
    }
    if (report > 0) {
        l->report_ms = report * 1000u;
    }
    l->next_ping = now + l->ping_ms;
    l->next_report = now;
    l->reported = false;
    owl_values_mark_all(l->values);
    if (declare) {
        queue_declare(l);
    } else {
        // a value declared after the HELLO went is declared now, in the session
        l->declared = true;
        bool same = owl_values_declaration_crc(l->values) == l->hello_declaration;
        l->declared_version = same ? l->values->version : l->values->version - 1;
    }
    say(l, "welcome: session %u, ping %u s, report %u s%s%s", (unsigned)h->session, (unsigned)(l->ping_ms / 1000),
        (unsigned)(l->report_ms / 1000), declare ? ", declare" : "", wiring != l->wiring_crc ? ", a new wiring follows" : "");
}

/** The values are the ones the server has: declared, and not changed since (a new wiring changes them). */
static bool declared_now(const owl_link *l)
{
    return l->declared && l->values->version == l->declared_version;
}

/**
 * The wishes of a SET or a REPORT's ACK: read whole first, then carried out; false when they do not read.
 * They are numbered by the declaration the server has: values changed since are not those numbers any more,
 * so none is carried out - one would land on another device. The server says them again once it has the new
 * declaration (docs/PROTOCOL.md 6).
 */
static bool take_wishes(owl_link *l, owl_r *r)
{
    if (!declared_now(l)) {
        say(l, "wishes for the values before the new wiring: not carried out");
        return true;
    }
    owl_r check = *r;
    uint8_t count = owl_r_u8(&check);
    char text[256];
    for (int i = 0; i < count && !check.bad; i++) {
        uint8_t number = owl_r_u8(&check);
        if (number >= l->values->count) {
            return false;
        }
        switch (l->values->items[number].type) {
        case OWL_INT:
        case OWL_FLOAT:
            owl_r_u32(&check);
            break;
        case OWL_BOOL:
            owl_r_u8(&check);
            break;
        default:
            owl_r_str8(&check, text, sizeof text);
            break;
        }
    }
    if (check.bad) {
        return false;
    }

    count = owl_r_u8(r);
    for (int i = 0; i < count; i++) {
        uint8_t number = owl_r_u8(r);
        owl_value *v = &l->values->items[number];
        bool fits = true;
        switch (v->type) {
        case OWL_INT: {
            int32_t x = owl_r_i32(r);
            if (v->writable) {
                owl_values_set_int(l->values, number, x);
            }
            break;
        }
        case OWL_FLOAT: {
            float x = owl_r_f32(r);
            if (v->writable) {
                owl_values_set_float(l->values, number, x);
            }
            break;
        }
        case OWL_BOOL: {
            bool x = owl_r_u8(r) != 0;
            if (v->writable) {
                owl_values_set_bool(l->values, number, x);
            }
            break;
        }
        default:
            owl_r_str8(r, text, sizeof text);
            fits = strlen(text) <= OWL_TEXT_MAX;
            if (v->writable && fits) {
                owl_values_set_text(l->values, number, text);
            }
            break;
        }
        if (v->writable && fits) {
            // marked as changed even when it was so already: the report says it done
            l->values->changed[number / 32] |= 1u << (number % 32);
            l->wishes++;
            say(l, "wish: %s.%s", v->device, v->name);
            if (l->hooks.wish) {
                l->hooks.wish(l->hooks.ctx, number);
            }
        }
    }
    return true;
}

static void on_ack(owl_link *l, owl_r *r, uint64_t now)
{
    uint32_t acked = owl_r_u32(r);
    if (r->bad || l->out_type == 0) {
        return;
    }
    bool ours = false;
    for (int i = 0; i < l->out_sends; i++) {
        if (l->out_seqs[i] == acked) {
            ours = true;
        }
    }
    if (!ours) {
        return;
    }
    uint8_t type = l->out_type;
    bool last = l->out_last != 0;
    l->out_type = 0;
    switch (type) {
    case OWL_DECLARE:
        if (last) {
            l->declared = true;
            l->declared_version = l->declaring_version;
            l->declares++;
            owl_values_mark_all(l->values);
        }
        break;
    case OWL_REPORT:
        l->reports++;
        if (owl_r_left(r) > 0) {
            take_wishes(l, r);
        }
        break;
    case OWL_PING:
        l->pings++;
        if (owl_r_left(r) >= 8) {
            // the server's clock again: the board's own drifts, a minute a month, from the WELCOME's alone
            uint64_t time = owl_r_u64(r);
            if (!r->bad) {
                l->server_ms = time;
                l->server_ms_at = now;
            }
        }
        break;
    default:
        break;
    }
}

static int display_index(const owl_link *l, uint8_t device)
{
    for (int i = 0; i < l->display_count; i++) {
        if (l->display_device[i] == device) {
            return i;
        }
    }
    return -1;
}

static void frame_pixels(void *ctx, const uint16_t *px, size_t n)
{
    owl_link *l = (owl_link *)ctx;
    if (l->hooks.frame_pixels) {
        l->hooks.frame_pixels(l->hooks.ctx, l->tr_device, px, n);
    }
}

/** Whether it takes firmware signed by this key (docs/PROTOCOL.md 12): it has a slot to write, a signer, and the key is its signer's. */
static bool takes_firmware(const owl_link *l, const uint8_t key[OWL_PUBLIC_KEY])
{
    if (!takes_any_firmware(l)) {
        return false;
    }
    uint8_t digest[32];
    owl_port_sha256(key, OWL_PUBLIC_KEY, digest);
    return memcmp(digest, l->signer, OWL_SIGNER) == 0;
}

static void on_start(owl_link *l, const owl_header *h, owl_r *r)
{
    uint8_t number = owl_r_u8(r);
    uint8_t kind = owl_r_u8(r);
    uint8_t device = owl_r_u8(r);
    uint32_t size = owl_r_u32(r);
    uint32_t crc = owl_r_u32(r);
    uint16_t chunk = owl_r_u16(r);
    uint16_t chunks = owl_r_u16(r);
    uint8_t key[OWL_PUBLIC_KEY];
    uint8_t signature[OWL_SIGNATURE];
    const bool firmware = kind == OWL_KIND_FIRMWARE;
    if (firmware) {
        owl_r_bytes(r, key, sizeof key);
        owl_r_bytes(r, signature, sizeof signature);
    }
    if (r->bad || kind < OWL_KIND_WIRING || kind > OWL_KIND_FIRMWARE) {
        return;
    }

    uint8_t status = OWL_START_SEND;
    // a frame, a screen's settings, values or histories are for one of its displays
    const bool for_display = kind != OWL_KIND_WIRING && !firmware;
    int shown = for_display ? display_index(l, device) : -1;
    // a screen's values and histories are news for what it shows: never what it has
    const bool news = kind == OWL_KIND_VALUES || kind == OWL_KIND_HISTORIES;
    if (kind == OWL_KIND_WIRING && l->wiring_bytes_crc != 0 && l->wiring_bytes_crc == crc) {
        status = OWL_START_HAVE;
    } else if (!news && shown >= 0 && l->display_crc[shown] != 0 && l->display_crc[shown] == crc) {
        status = OWL_START_HAVE;
    } else if (kind == OWL_KIND_WIRING && size > OWL_WIRING_MAX) {
        status = OWL_START_TOO_BIG;
    } else if (for_display && shown < 0) {
        status = OWL_START_TOO_BIG;             // not one of its displays
    } else if (kind == OWL_KIND_SCREEN && (size > OWL_SCREEN_SETTINGS_MAX || !l->hooks.screen)) {
        status = OWL_START_TOO_BIG;             // more than it takes, or a firmware that draws no screen itself
    } else if (kind == OWL_KIND_VALUES && (size > OWL_SCREEN_VALUES_MAX || !l->hooks.screen_values)) {
        status = OWL_START_TOO_BIG;
    } else if (kind == OWL_KIND_HISTORIES && (size > OWL_SCREEN_HISTORIES_MAX || !l->hooks.screen_histories)) {
        status = OWL_START_TOO_BIG;
    } else if (firmware && (size == 0 || !takes_firmware(l, key))) {
        status = OWL_START_TOO_BIG;             // no slot to write, no signer, or another key's firmware
    } else {
        // a START again (its ACK was lost) begins the same transfer again: no DATA came before its ACK
        transfer_cancel(l);
        // a frame is drawn as it comes and a firmware goes to its slot as it comes: neither is held whole
        uint8_t *bytes = NULL;
        if (!firmware) {
            size_t need = kind == OWL_KIND_FRAME ? OWL_FRAME_WORK : (size > 0 ? size : 1);
            bytes = (uint8_t *)malloc(need);
        }
        l->tr_bytes = bytes;
        uint32_t pixels = 0;
        if (!firmware && l->tr_bytes == NULL) {
            status = OWL_START_BUSY;
        } else if (kind == OWL_KIND_FRAME && (!l->hooks.frame_begin || !l->hooks.frame_begin(l->hooks.ctx, device, &pixels))) {
            free(l->tr_bytes);
            l->tr_bytes = NULL;
            status = OWL_START_TOO_BIG;
        } else if (firmware && !l->hooks.firmware_begin(l->hooks.ctx, size)) {
            status = OWL_START_TOO_BIG;         // bigger than its slot, or the slot did not open
        } else {
            l->tr_on = true;
            l->tr_number = number;
            l->tr_kind = kind;
            l->tr_device = device;
            l->tr_size = size;
            l->tr_crc = crc;
            l->tr_chunk = chunk;
            l->tr_chunks = chunks;
            l->tr_next = 0;
            l->tr_filled = 0;
            l->tr_running = 0;
            l->tr_good = true;
            if (kind == OWL_KIND_FRAME) {
                owl_frame_begin(&l->frame, pixels, l->tr_bytes, frame_pixels, l);
            }
            if (firmware) {
                memcpy(l->tr_key, key, sizeof key);
                memcpy(l->tr_signature, signature, sizeof signature);
                memset(l->tr_head, 0, sizeof l->tr_head);
                owl_port_sha256_begin();
                say(l, "a firmware over the air: %u bytes", (unsigned)size);
            }
        }
    }
    l->done_on = false;
    send_ack(l, h->seq, &status, 1);
}

static void on_data(owl_link *l, const owl_header *h, owl_r *r)
{
    uint8_t number = owl_r_u8(r);
    uint16_t index = owl_r_u16(r);
    if (r->bad || !l->tr_on || number != l->tr_number) {
        return;
    }
    size_t len = owl_r_left(r);
    const uint8_t *bytes = r->p + r->at;
    if (index == l->tr_next && l->tr_next < l->tr_chunks) {
        uint32_t at = (uint32_t)l->tr_next * l->tr_chunk;
        uint32_t length = l->tr_size - at < l->tr_chunk ? l->tr_size - at : l->tr_chunk;
        if (at < l->tr_size && len == length) {
            l->tr_running = owl_crc32(l->tr_running, bytes, len);
            if (l->tr_kind == OWL_KIND_FIRMWARE) {
                owl_port_sha256_add(bytes, len);
                if (at < OWL_APP_HEAD) {
                    size_t head = OWL_APP_HEAD - at < len ? OWL_APP_HEAD - at : len;
                    memcpy(l->tr_head + at, bytes, head);
                }
                if (l->tr_good && !l->hooks.firmware_write(l->hooks.ctx, bytes, len)) {
                    l->tr_good = false;             // the slot would not take it: its DONE says so
                }
            } else if (l->tr_kind != OWL_KIND_FRAME) {
                memcpy(l->tr_bytes + at, bytes, len);
            } else if (l->tr_good) {
                l->tr_good = owl_frame_feed(&l->frame, bytes, len);
            }
            l->tr_filled += length;
            l->tr_next++;
        }
    }
    uint8_t more[3];
    more[0] = number;
    owl_put_u16(more + 1, l->tr_next);
    send_ack(l, h->seq, more, sizeof more);
}

/**
 * A firmware's DONE (docs/PROTOCOL.md 12): whole, then its signature - for this controller - over what came under the
 * key its START named, then its slot, then no older than the one it runs. An app whose header names no version is the
 * slot's to refuse (firmware_end).
 */
static uint8_t firmware_done(owl_link *l, bool whole)
{
    uint8_t image[32];
    owl_port_sha256_end(image);
    if (!whole) {
        l->hooks.firmware_end(l->hooks.ctx, false);
        return OWL_DONE_CRC;
    }
    uint8_t digest[32];
    owl_firmware_digest(l->id, image, digest);
    if (!owl_port_verify(l->tr_key, digest, l->tr_signature)) {
        say(l, "a firmware whose signature does not hold: not taken");
        l->hooks.firmware_end(l->hooks.ctx, false);
        return OWL_DONE_UNSIGNED;
    }
    if (!l->tr_good) {
        l->hooks.firmware_end(l->hooks.ctx, false);
        return OWL_DONE_UNUSABLE;
    }
    char version[33];
    if (owl_app_version(l->tr_head, version) && owl_version_older(version, l->firmware)) {
        say(l, "an older firmware (%s, it runs %s): not taken", version, l->firmware);
        l->hooks.firmware_end(l->hooks.ctx, false);
        return OWL_DONE_OLDER;
    }
    return l->hooks.firmware_end(l->hooks.ctx, true);
}

static void on_done(owl_link *l, const owl_header *h, owl_r *r, uint64_t now)
{
    uint8_t number = owl_r_u8(r);
    if (r->bad) {
        return;
    }
    uint8_t result;
    if (l->done_on && l->done_transfer == number) {
        result = l->done_result;            // the DONE sent again: its ACK was lost - the same answer
    } else if (!l->tr_on || l->tr_number != number) {
        result = OWL_DONE_CRC;
    } else {
        bool whole = l->tr_next == l->tr_chunks && l->tr_filled == l->tr_size && l->tr_running == l->tr_crc;
        if (l->tr_kind == OWL_KIND_FIRMWARE) {
            result = firmware_done(l, whole);
            if (result == OWL_DONE_KEPT) {
                l->firmwares++;
                l->restart_due = now + FIRMWARE_RESTART_MS;
                say(l, "the new firmware is written: it starts in a moment, on trial");
            }
        } else if (!whole) {
            result = OWL_DONE_CRC;
        } else if (l->tr_kind == OWL_KIND_WIRING) {
            result = l->hooks.wiring ? l->hooks.wiring(l->hooks.ctx, l->tr_bytes, l->tr_size, l->tr_crc) : OWL_DONE_UNUSABLE;
            if (result == OWL_DONE_KEPT) {
                l->wiring_bytes_crc = l->tr_crc;
                l->wirings++;
            }
        } else if (l->tr_kind == OWL_KIND_SCREEN) {
            result = l->hooks.screen ? l->hooks.screen(l->hooks.ctx, l->tr_device, l->tr_bytes, l->tr_size, l->tr_crc) : OWL_DONE_UNUSABLE;
            int shown = display_index(l, l->tr_device);
            if (result == OWL_DONE_KEPT && shown >= 0) {
                l->display_crc[shown] = l->tr_crc;
                l->screens++;
            }
        } else if (l->tr_kind == OWL_KIND_VALUES) {
            result = l->hooks.screen_values ? l->hooks.screen_values(l->hooks.ctx, l->tr_device, l->tr_bytes, l->tr_size) : OWL_DONE_UNUSABLE;
        } else if (l->tr_kind == OWL_KIND_HISTORIES) {
            result = l->hooks.screen_histories ? l->hooks.screen_histories(l->hooks.ctx, l->tr_device, l->tr_bytes, l->tr_size)
                                               : OWL_DONE_UNUSABLE;
        } else {
            result = l->tr_good && owl_frame_end(&l->frame) ? OWL_DONE_KEPT : OWL_DONE_UNUSABLE;
        }
        if (l->tr_kind == OWL_KIND_FRAME) {
            if (l->hooks.frame_end) {
                l->hooks.frame_end(l->hooks.ctx, l->tr_device, result == OWL_DONE_KEPT);
            }
            int shown = display_index(l, l->tr_device);
            if (result == OWL_DONE_KEPT && shown >= 0) {
                l->display_crc[shown] = l->tr_crc;
                l->frames++;
            }
        }
        l->done_on = true;
        l->done_transfer = number;
        l->done_result = result;
        free(l->tr_bytes);
        l->tr_bytes = NULL;
        l->tr_on = false;
    }
    send_ack(l, h->seq, &result, 1);
}

static void on_config(owl_link *l, const owl_header *h, owl_r *r)
{
    uint16_t ping = owl_r_u16(r);
    uint16_t report = owl_r_u16(r);
    if (r->bad) {
        return;
    }
    send_ack(l, h->seq, NULL, 0);
    if (ping > 0) {
        l->ping_ms = ping * 1000u;
    }
    if (report > 0) {
        l->report_ms = report * 1000u;
    }
    if ((h->flags & OWL_F_RESTART) && l->hooks.restart) {
        say(l, "restart, as the server asked");
        l->hooks.restart(l->hooks.ctx);
    }
}

/** A plain ERROR's nonce, after its code and text: the one of the last HELLO this controller said (docs/PROTOCOL.md 5). */
static bool answers_our_hello(const owl_link *l, const uint8_t *body, size_t len)
{
    if (len < 2) {
        return false;
    }
    size_t at = 2 + (size_t)body[1];        // past the code and the text
    return len >= at + OWL_NONCE && memcmp(body + at, l->board_nonce, OWL_NONCE) == 0;
}

static void on_error(owl_link *l, owl_r *r, uint64_t now)
{
    uint8_t code = owl_r_u8(r);
    char text[64];
    owl_r_str8(r, text, sizeof text);
    if (r->bad) {
        text[0] = 0;
    }
    for (char *c = text; *c != 0; c++) {
        if ((unsigned char)*c < 0x20 || *c == 0x7f) {
            *c = '?';                       // a line of its own in the log would pass for the controller's (the USB console)
        }
    }
    l->last_error = code;
    say(l, "error %u: %s%s%s", (unsigned)code, owl_link_error_words(code), text[0] ? ", the server says: " : "", text);
    switch (code) {
    case OWL_E_OLD_HELLO:
        if (l->stage == OWL_LINK_HELLO) {
            l->hello_due = now;             // its count is on already: HELLO again, now
        }
        break;
    case OWL_E_NO_SESSION:
        start_hello(l, now);
        break;
    case OWL_E_BUSY:
        start_hello(l, now);
        l->hello_due = now + BUSY_PAUSE_MS;
        break;
    case OWL_E_TRANSFER:
        transfer_cancel(l);
        break;
    case OWL_E_UNKNOWN:
        wait_for(l, now, WAIT_UNKNOWN_MS);
        break;
    case OWL_E_WRONG_KEY:
        wait_for(l, now, WAIT_WRONG_KEY_MS);
        break;
    case OWL_E_REFUSED:
        wait_for(l, now, WAIT_REFUSED_MS);
        break;
    case OWL_E_VERSION:
        wait_for(l, now, WAIT_VERSION_MS);
        break;
    default:
        break;
    }
}

void owl_link_packet(owl_link *l, uint8_t *d, size_t n, uint64_t now)
{
    owl_header h;
    if (l->stage == OWL_LINK_OFF || !owl_header_read(d, n, &h)) {
        return;
    }

    if (h.flags & OWL_F_PLAIN) {
        // Anyone on the way can make a plain packet. "No such session" is believed as it is: a restarted server can
        // neither seal it nor know the HELLO it answers, and it costs a HELLO, nothing more. Any other plain ERROR
        // answers a HELLO and says that HELLO's nonce back (docs/PROTOCOL.md 5): one that does not is somebody
        // else's, sending the controller away for an hour.
        if (h.type == OWL_ERROR && h.session == 0 && h.length >= 1) {
            bool believed = d[OWL_HEADER] == OWL_E_NO_SESSION
                            || (l->stage == OWL_LINK_HELLO && answers_our_hello(l, d + OWL_HEADER, h.length));
            if (believed) {
                owl_r r;
                owl_r_init(&r, d + OWL_HEADER, h.length);
                on_error(l, &r, now);
            }
        }
        return;
    }

    if (h.type == OWL_WELCOME) {
        if (l->stage == OWL_LINK_HELLO) {
            on_welcome(l, d, n, &h, now);
        }
        return;
    }

    if (l->stage != OWL_LINK_SESSION || h.session != l->session || !replay_fresh(l, h.seq)) {
        return;
    }
    uint8_t *body;
    size_t len;
    if (!owl_open(l->down, d, n, &h, &body, &len)) {
        return;
    }
    replay_mark(l, h.seq);

    owl_r r;
    owl_r_init(&r, body, len);
    switch (h.type) {
    case OWL_ACK:
        on_ack(l, &r, now);
        break;
    case OWL_SET:
        if (take_wishes(l, &r)) {
            send_ack(l, h.seq, NULL, 0);
        }
        break;
    case OWL_CONFIG:
        on_config(l, &h, &r);
        break;
    case OWL_START:
        on_start(l, &h, &r);
        break;
    case OWL_DATA:
        on_data(l, &h, &r);
        break;
    case OWL_DONE:
        on_done(l, &h, &r, now);
        break;
    case OWL_ERROR:
        on_error(l, &r, now);
        break;
    default:
        break;
    }
}

void owl_link_displays(owl_link *l, const uint8_t *devices, int count)
{
    l->display_count = count > OWL_MAX_DISPLAYS ? OWL_MAX_DISPLAYS : count;
    for (int i = 0; i < l->display_count; i++) {
        l->display_device[i] = devices[i];
        l->display_crc[i] = 0;
    }
}

void owl_link_display_shows(owl_link *l, uint8_t device, uint32_t crc)
{
    int shown = display_index(l, device);
    if (shown >= 0) {
        l->display_crc[shown] = crc;
    }
}

void owl_link_bye(owl_link *l, uint64_t now)
{
    (void)now;
    if (l->stage != OWL_LINK_SESSION) {
        return;
    }
    uint8_t body[96];
    owl_w w;
    owl_w_init(&w, body, sizeof body);
    write_ping(l, &w);
    if (!w.bad) {
        send_sealed(l, OWL_PING, OWL_F_BYE, body, w.len);
    }
    transfer_cancel(l);
    l->stage = OWL_LINK_OFF;
}

const char *owl_link_stage_word(const owl_link *l)
{
    switch (l->stage) {
    case OWL_LINK_HELLO:
        return "hello";
    case OWL_LINK_SESSION:
        return "online";
    case OWL_LINK_WAIT:
        return "wait";
    default:
        return "off";
    }
}

const char *owl_link_error_words(uint8_t code)
{
    switch (code) {
    case OWL_E_UNKNOWN:
        return "not known to the server";
    case OWL_E_WRONG_KEY:
        return "wrong key: set the new setup line";
    case OWL_E_REFUSED:
        return "refused: the owner's account is blocked or gone";
    case OWL_E_OLD_HELLO:
        return "an old HELLO";
    case OWL_E_BUSY:
        return "the server is busy";
    case OWL_E_VERSION:
        return "a firmware the server does not speak: update it";
    case OWL_E_TRANSFER:
        return "a transfer failed";
    case OWL_E_NO_SESSION:
        return "the server has no such session";
    case 0:
        return "";
    default:
        return "an error the firmware does not know";
    }
}
