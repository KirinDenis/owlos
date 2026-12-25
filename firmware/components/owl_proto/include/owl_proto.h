// The OWLOS board protocol, version 1 (docs/PROTOCOL.md): its numbers, the
// packet, sealing, the keys and the setup line. The C twin of
// server/Owlos.Protocol; a change here is a change there.
#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#define OWL_MAGIC 0x534C574Fu       // "OWLS" on the wire
#define OWL_VERSION 1
#define OWL_HEADER 15
#define OWL_TAG 16
#define OWL_MAX_PACKET 1400
#define OWL_MAX_BODY (OWL_MAX_PACKET - OWL_HEADER - OWL_TAG)
#define OWL_NONCE 16
#define OWL_ID 16
#define OWL_SECRET 32
#define OWL_KEY 16
#define OWL_HELLO_PREFIX (1 + OWL_ID + OWL_NONCE)
#define OWL_WELCOME_PREFIX OWL_NONCE
#define OWL_MAX_VALUES 128
#define OWL_WINDOW 8

enum {
    OWL_HELLO = 1,
    OWL_WELCOME = 2,
    OWL_DATA = 4,
    OWL_START = 5,
    OWL_ACK = 8,
    OWL_DONE = 16,
    OWL_ERROR = 32,
    OWL_PING = 64,
    OWL_DECLARE = 65,
    OWL_REPORT = 66,
    OWL_SET = 67,
    OWL_FORWARD = 68,
    OWL_CONFIG = 128,
};

enum {
    OWL_F_LAST = 0x0001,
    OWL_F_RETRY = 0x0002,
    OWL_F_BYE = 0x0010,
    OWL_F_RESTART = 0x0020,
    OWL_F_PLAIN = 0x0040,
};

/** ERROR codes (docs/PROTOCOL.md 5, ERROR). */
enum {
    OWL_E_UNKNOWN = 1,
    OWL_E_WRONG_KEY = 2,
    OWL_E_REFUSED = 3,
    OWL_E_OLD_HELLO = 4,
    OWL_E_BUSY = 5,
    OWL_E_VERSION = 6,
    OWL_E_TRANSFER = 7,
    OWL_E_NO_SESSION = 8,
};

/** A value's type, as DECLARE says it. */
enum {
    OWL_TEXT = 0,
    OWL_INT = 1,
    OWL_FLOAT = 2,
    OWL_BOOL = 3,
};

/** A transfer's kind (START). */
enum {
    OWL_KIND_WIRING = 1,
    OWL_KIND_FRAME = 2,
    OWL_KIND_SCREEN = 3,        // the settings of a screen the controller draws itself (docs/PROTOCOL.md 8.1)
    OWL_KIND_VALUES = 4,        // such a screen's other controllers' values (8.2)
    OWL_KIND_HISTORIES = 5,     // its histories (8.3)
    OWL_KIND_FIRMWARE = 6,      // a firmware over the air (12)
};

/** The most bytes of a screen's settings, values and histories a controller takes (the server's BuiltScreens). */
/** A firmware over the air (docs/PROTOCOL.md 12): its signer's fingerprint, the key in its START, its signature. */
#define OWL_SIGNER 16
#define OWL_PUBLIC_KEY 65
#define OWL_SIGNATURE 64
#define OWL_SCREEN_SETTINGS_MAX 4096
#define OWL_SCREEN_VALUES_MAX 8192
#define OWL_SCREEN_HISTORIES_MAX 16384

/** START's answer, DONE's answer. */
enum {
    OWL_START_SEND = 0,
    OWL_START_HAVE = 1,
    OWL_START_TOO_BIG = 2,
    OWL_START_BUSY = 3,
};

enum {
    OWL_DONE_KEPT = 0,
    OWL_DONE_CRC = 1,
    OWL_DONE_UNUSABLE = 2,
    OWL_DONE_UNSIGNED = 3,      // a firmware whose signature does not hold (docs/PROTOCOL.md 12)
    OWL_DONE_OLDER = 4,         // a firmware older than the one it runs (12)
};

/** The first bytes of an ESP-IDF app, as far as the version its header names (esp_app_desc_t). */
#define OWL_APP_HEAD 80

/** The waits of a message that needs an ACK, after each of its four sends, ms. */
extern const uint32_t owl_waits[4];

typedef struct {
    uint8_t type;
    uint16_t session;
    uint32_t seq;
    uint16_t length;
    uint16_t flags;
} owl_header;

/** A datagram's header, checked: the magic, the length against the datagram. */
bool owl_header_read(const uint8_t *datagram, size_t n, owl_header *h);

/** The clear prefix of a type: HELLO's id and nonce, WELCOME's nonce. */
size_t owl_prefix_size(uint8_t type);

/**
 * A sealed packet into out (at least OWL_HEADER + prefix + body + OWL_TAG
 * bytes): the header, the clear prefix, the body sealed with key, the tag.
 * Returns its length, 0 if the body is too big or sealing failed.
 */
size_t owl_seal(const uint8_t key[OWL_KEY], uint8_t type, uint16_t session, uint32_t seq, uint16_t flags,
                const uint8_t *prefix, size_t prefix_len, const uint8_t *body, size_t body_len, uint8_t *out);

/**
 * Opens a sealed packet in place: on true, *body points at the sealed part
 * opened, *len its bytes. False when it is plain, the sizes do not match or
 * the tag does not open.
 */
bool owl_open(const uint8_t key[OWL_KEY], uint8_t *packet, size_t n, const owl_header *h,
              uint8_t **body, size_t *len);

/** HKDF-SHA256 (RFC 5869) of the secret, for out_len up to 32 bytes. */
void owl_hkdf(const uint8_t *secret, size_t secret_len, const uint8_t *salt, size_t salt_len,
              const char *info, uint8_t *out, size_t out_len);

/** The key of one HELLO. */
void owl_key_hello(const uint8_t secret[OWL_SECRET], const uint8_t board_nonce[OWL_NONCE], uint8_t key[OWL_KEY]);

/** The two keys of a session: the controller's to the server, the server's to the controller. */
void owl_key_link(const uint8_t secret[OWL_SECRET], const uint8_t board_nonce[OWL_NONCE],
                  const uint8_t server_nonce[OWL_NONCE], uint8_t up[OWL_KEY], uint8_t down[OWL_KEY]);

/** What the setup line says (docs/PROTOCOL.md 10). */
typedef struct {
    char host[254];
    uint16_t port;
    uint8_t id[OWL_ID];
    uint8_t secret[OWL_SECRET];
} owl_setup;

/** "owl1 <host> <port> <id> <secret>", checked as the server checks it. */
bool owl_setup_parse(const char *line, owl_setup *out);

/** The id as the panel writes it: 32 small hex digits. */
void owl_id_text(const uint8_t id[OWL_ID], char out[33]);

/** A signer as text (docs/PROTOCOL.md 12): 22 characters of base64url into its 16 bytes; false when it is not that. */
bool owl_signer_parse(const char *text, uint8_t out[OWL_SIGNER]);

/** A signer's 16 bytes as their 22 characters of base64url. */
void owl_signer_text(const uint8_t signer[OWL_SIGNER], char out[23]);

/**
 * What a firmware's signature is over (docs/PROTOCOL.md 12): the SHA-256 of "OWLOS firmware", this controller's id
 * and the SHA-256 of all the firmware's bytes (image) - a firmware signed for one controller holds on no other.
 */
void owl_firmware_digest(const uint8_t id[OWL_ID], const uint8_t image[32], uint8_t out[32]);

/**
 * The version an ESP-IDF app names in its first bytes: the image's magic, esp_app_desc_t's after the image's and its
 * first segment's headers (at 32), its version (32 characters at 48); false when they are not an app's.
 */
bool owl_app_version(const uint8_t head[OWL_APP_HEAD], char out[33]);

/**
 * Whether firmware a is an older OWLOS than b (docs/PROTOCOL.md 12): the numbers of each up to a "+" or a "-"
 * ("0.1.0+3fa2c1d09e8b" is 0, 1, 0), one by one. Two builds of one OWLOS are neither; a version that starts with
 * no number is never older. As the server's FirmwareSignature.Older.
 */
bool owl_version_older(const char *a, const char *b);
