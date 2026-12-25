#include "owl_proto.h"

#include <string.h>

#include "owl_port.h"
#include "owl_wire.h"

const uint32_t owl_waits[4] = { 500, 1000, 2000, 4000 };

bool owl_header_read(const uint8_t *datagram, size_t n, owl_header *h)
{
    if (n < OWL_HEADER || n > OWL_MAX_PACKET || owl_get_u32(datagram) != OWL_MAGIC) {
        return false;
    }
    h->type = datagram[4];
    h->session = owl_get_u16(datagram + 5);
    h->seq = owl_get_u32(datagram + 7);
    h->length = owl_get_u16(datagram + 11);
    h->flags = owl_get_u16(datagram + 13);
    if (h->length > OWL_MAX_BODY) {
        return false;
    }
    size_t tag = (h->flags & OWL_F_PLAIN) ? 0 : OWL_TAG;
    return n == OWL_HEADER + h->length + tag;
}

size_t owl_prefix_size(uint8_t type)
{
    if (type == OWL_HELLO) {
        return OWL_HELLO_PREFIX;
    }
    if (type == OWL_WELCOME) {
        return OWL_WELCOME_PREFIX;
    }
    return 0;
}

static void nonce_of(uint32_t seq, uint8_t nonce[12])
{
    memset(nonce, 0, 12);
    owl_put_u32(nonce, seq);
}

size_t owl_seal(const uint8_t key[OWL_KEY], uint8_t type, uint16_t session, uint32_t seq, uint16_t flags,
                const uint8_t *prefix, size_t prefix_len, const uint8_t *body, size_t body_len, uint8_t *out)
{
    size_t length = prefix_len + body_len;
    if (length > OWL_MAX_BODY) {
        return 0;
    }
    owl_put_u32(out, OWL_MAGIC);
    out[4] = type;
    owl_put_u16(out + 5, session);
    owl_put_u32(out + 7, seq);
    owl_put_u16(out + 11, (uint16_t)length);
    owl_put_u16(out + 13, (uint16_t)(flags & ~OWL_F_PLAIN));
    if (prefix_len > 0) {
        memcpy(out + OWL_HEADER, prefix, prefix_len);
    }
    uint8_t *sealed = out + OWL_HEADER + prefix_len;
    if (body_len > 0) {
        memmove(sealed, body, body_len);
    }
    uint8_t nonce[12];
    nonce_of(seq, nonce);
    if (!owl_port_seal(key, nonce, out, OWL_HEADER + prefix_len, sealed, body_len, out + OWL_HEADER + length)) {
        return 0;
    }
    return OWL_HEADER + length + OWL_TAG;
}

bool owl_open(const uint8_t key[OWL_KEY], uint8_t *packet, size_t n, const owl_header *h,
              uint8_t **body, size_t *len)
{
    size_t prefix = owl_prefix_size(h->type);
    if ((h->flags & OWL_F_PLAIN) || h->length < prefix || n != OWL_HEADER + (size_t)h->length + OWL_TAG) {
        return false;
    }
    size_t sealed_len = h->length - prefix;
    uint8_t *sealed = packet + OWL_HEADER + prefix;
    uint8_t nonce[12];
    nonce_of(h->seq, nonce);
    if (!owl_port_open(key, nonce, packet, OWL_HEADER + prefix, sealed, sealed_len, packet + OWL_HEADER + h->length)) {
        return false;
    }
    *body = sealed;
    *len = sealed_len;
    return true;
}

void owl_hkdf(const uint8_t *secret, size_t secret_len, const uint8_t *salt, size_t salt_len,
              const char *info, uint8_t *out, size_t out_len)
{
    uint8_t prk[32];
    owl_port_hmac(salt, salt_len, secret, secret_len, NULL, 0, prk);
    uint8_t one = 1;
    uint8_t t[32];
    owl_port_hmac(prk, sizeof prk, (const uint8_t *)info, strlen(info), &one, 1, t);
    memcpy(out, t, out_len > 32 ? 32 : out_len);
    memset(prk, 0, sizeof prk);
    memset(t, 0, sizeof t);
}

void owl_key_hello(const uint8_t secret[OWL_SECRET], const uint8_t board_nonce[OWL_NONCE], uint8_t key[OWL_KEY])
{
    owl_hkdf(secret, OWL_SECRET, board_nonce, OWL_NONCE, "owlos v1 hello", key, OWL_KEY);
}

void owl_key_link(const uint8_t secret[OWL_SECRET], const uint8_t board_nonce[OWL_NONCE],
                  const uint8_t server_nonce[OWL_NONCE], uint8_t up[OWL_KEY], uint8_t down[OWL_KEY])
{
    uint8_t salt[OWL_NONCE * 2];
    memcpy(salt, board_nonce, OWL_NONCE);
    memcpy(salt + OWL_NONCE, server_nonce, OWL_NONCE);
    uint8_t both[OWL_KEY * 2];
    owl_hkdf(secret, OWL_SECRET, salt, sizeof salt, "owlos v1 link", both, sizeof both);
    memcpy(up, both, OWL_KEY);
    memcpy(down, both + OWL_KEY, OWL_KEY);
    memset(both, 0, sizeof both);
}

static int hex_digit(char c)
{
    if (c >= '0' && c <= '9') {
        return c - '0';
    }
    if (c >= 'a' && c <= 'f') {
        return c - 'a' + 10;
    }
    if (c >= 'A' && c <= 'F') {
        return c - 'A' + 10;
    }
    return -1;
}

static int base64url_digit(char c)
{
    if (c >= 'A' && c <= 'Z') {
        return c - 'A';
    }
    if (c >= 'a' && c <= 'z') {
        return c - 'a' + 26;
    }
    if (c >= '0' && c <= '9') {
        return c - '0' + 52;
    }
    if (c == '-') {
        return 62;
    }
    if (c == '_') {
        return 63;
    }
    return -1;
}

/** count base64url characters into exactly size bytes, the bits past them dropped; false when one is not base64url. */
static bool base64url_bytes(const char *text, size_t count, uint8_t *out, size_t size)
{
    uint32_t bits = 0;
    int held = 0;
    size_t made = 0;
    for (size_t i = 0; i < count; i++) {
        int d = base64url_digit(text[i]);
        if (d < 0) {
            return false;
        }
        bits = (bits << 6) | (uint32_t)d;
        held += 6;
        if (held >= 8) {
            held -= 8;
            if (made < size) {
                out[made++] = (uint8_t)(bits >> held);
            }
        }
    }
    return made == size;
}

/** The next word of a line: its start and length; 0 at the end. */
static size_t word(const char **at, const char **start)
{
    const char *p = *at;
    while (*p == ' ') {
        p++;
    }
    *start = p;
    while (*p != 0 && *p != ' ') {
        p++;
    }
    *at = p;
    return (size_t)(p - *start);
}

bool owl_setup_parse(const char *line, owl_setup *out)
{
    char copy[400];
    size_t n = strlen(line);
    while (n > 0 && (line[n - 1] == '\r' || line[n - 1] == '\n' || line[n - 1] == ' ')) {
        n--;
    }
    if (n >= sizeof copy) {
        return false;
    }
    memcpy(copy, line, n);
    copy[n] = 0;

    const char *at = copy;
    const char *w[6];
    size_t len[6];
    int count = 0;
    while (count < 6) {
        len[count] = word(&at, &w[count]);
        if (len[count] == 0) {
            break;
        }
        count++;
    }
    if (count != 5 || len[0] != 4 || memcmp(w[0], "owl1", 4) != 0 || len[1] > 253 || len[3] != 32 || len[4] != 43) {
        return false;
    }

    memset(out, 0, sizeof *out);
    memcpy(out->host, w[1], len[1]);
    out->host[len[1]] = 0;

    uint32_t port = 0;
    if (len[2] > 5) {
        return false;
    }
    for (size_t i = 0; i < len[2]; i++) {
        if (w[2][i] < '0' || w[2][i] > '9') {
            return false;
        }
        port = port * 10 + (uint32_t)(w[2][i] - '0');
    }
    if (port < 1 || port > 65535) {
        return false;
    }
    out->port = (uint16_t)port;

    for (int i = 0; i < OWL_ID; i++) {
        int high = hex_digit(w[3][i * 2]);
        int low = hex_digit(w[3][i * 2 + 1]);
        if (high < 0 || low < 0) {
            return false;
        }
        out->id[i] = (uint8_t)(high * 16 + low);
    }

    // 43 base64url characters: 258 bits, of which the first 256 are the secret.
    return base64url_bytes(w[4], 43, out->secret, OWL_SECRET);
}

bool owl_signer_parse(const char *text, uint8_t out[OWL_SIGNER])
{
    // 22 base64url characters: 132 bits, of which the first 128 are the fingerprint
    return strlen(text) == 22 && base64url_bytes(text, 22, out, OWL_SIGNER);
}

void owl_signer_text(const uint8_t signer[OWL_SIGNER], char out[23])
{
    static const char Digits[] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
    uint32_t bits = 0;
    int held = 0;
    size_t n = 0;
    for (int i = 0; i < OWL_SIGNER; i++) {
        bits = (bits << 8) | signer[i];
        held += 8;
        while (held >= 6) {
            held -= 6;
            out[n++] = Digits[(bits >> held) & 63];
        }
    }
    out[n++] = Digits[(bits << (6 - held)) & 63];   // the last 4 bits, and two zero bits after them
    out[n] = 0;
}

void owl_firmware_digest(const uint8_t id[OWL_ID], const uint8_t image[32], uint8_t out[32])
{
    static const char Words[] = "OWLOS firmware";
    const size_t words = sizeof Words - 1;
    uint8_t bytes[sizeof Words - 1 + OWL_ID + 32];
    memcpy(bytes, Words, words);
    memcpy(bytes + words, id, OWL_ID);
    memcpy(bytes + words + OWL_ID, image, 32);
    owl_port_sha256(bytes, sizeof bytes, out);
}

bool owl_app_version(const uint8_t head[OWL_APP_HEAD], char out[33])
{
    static const uint8_t magic[4] = { 0x32, 0x54, 0xCD, 0xAB };    // esp_app_desc_t's, 0xABCD5432
    if (head[0] != 0xE9 || memcmp(head + 32, magic, 4) != 0) {
        return false;
    }
    memcpy(out, head + 48, 32);
    out[32] = 0;
    return out[0] != 0;
}

/* the first three numbers of a version, a missing one 0; false when it starts with no number */
static bool version_numbers(const char *v, uint32_t out[3])
{
    out[0] = 0;
    out[1] = 0;
    out[2] = 0;
    if (v == NULL || v[0] < '0' || v[0] > '9') {
        return false;
    }
    for (int i = 0; i < 3 && *v >= '0' && *v <= '9'; i++) {
        uint32_t n = 0;
        while (*v >= '0' && *v <= '9') {
            n = n < 100000000u ? n * 10 + (uint32_t)(*v - '0') : n;    // a number too long stays as it was: no wrap
            v++;
        }
        out[i] = n;
        if (*v != '.') {
            break;
        }
        v++;
    }
    return true;
}

bool owl_version_older(const char *a, const char *b)
{
    uint32_t x[3];
    uint32_t y[3];
    if (!version_numbers(a, x) || !version_numbers(b, y)) {
        return false;
    }
    for (int i = 0; i < 3; i++) {
        if (x[i] != y[i]) {
            return x[i] < y[i];
        }
    }
    return false;
}

void owl_id_text(const uint8_t id[OWL_ID], char out[33])
{
    static const char Digits[] = "0123456789abcdef";
    for (int i = 0; i < OWL_ID; i++) {
        out[i * 2] = Digits[id[i] >> 4];
        out[i * 2 + 1] = Digits[id[i] & 15];
    }
    out[32] = 0;
}
