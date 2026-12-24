// owl_port.h on a board: AES-128-GCM and HMAC-SHA256 from mbedTLS (ESP-IDF's, with the chip's AES and
// SHA under it), random bytes from the chip's generator. The PC board's twin is firmware/pc/port_win.c.
#include <string.h>

#include "esp_random.h"
#include "mbedtls/gcm.h"
#include "mbedtls/md.h"
#include "owl_port.h"

bool owl_port_seal(const uint8_t key[16], const uint8_t nonce[12], const uint8_t *aad, size_t aad_len,
                   uint8_t *data, size_t len, uint8_t tag[16])
{
    mbedtls_gcm_context gcm;
    mbedtls_gcm_init(&gcm);
    bool ok = mbedtls_gcm_setkey(&gcm, MBEDTLS_CIPHER_ID_AES, key, 128) == 0 &&
              mbedtls_gcm_crypt_and_tag(&gcm, MBEDTLS_GCM_ENCRYPT, len, nonce, 12, aad, aad_len, data, data, 16, tag) == 0;
    mbedtls_gcm_free(&gcm);
    return ok;
}

bool owl_port_open(const uint8_t key[16], const uint8_t nonce[12], const uint8_t *aad, size_t aad_len,
                   uint8_t *data, size_t len, const uint8_t tag[16])
{
    mbedtls_gcm_context gcm;
    mbedtls_gcm_init(&gcm);
    bool ok = mbedtls_gcm_setkey(&gcm, MBEDTLS_CIPHER_ID_AES, key, 128) == 0 &&
              mbedtls_gcm_auth_decrypt(&gcm, len, nonce, 12, aad, aad_len, tag, 16, data, data) == 0;
    mbedtls_gcm_free(&gcm);
    return ok;
}

void owl_port_hmac(const uint8_t *key, size_t key_len, const uint8_t *a, size_t a_len, const uint8_t *b, size_t b_len,
                   uint8_t out[32])
{
    mbedtls_md_context_t md;
    mbedtls_md_init(&md);
    if (mbedtls_md_setup(&md, mbedtls_md_info_from_type(MBEDTLS_MD_SHA256), 1) != 0 ||
        mbedtls_md_hmac_starts(&md, key, key_len) != 0 || mbedtls_md_hmac_update(&md, a, a_len) != 0 ||
        (b_len > 0 && mbedtls_md_hmac_update(&md, b, b_len) != 0) || mbedtls_md_hmac_finish(&md, out) != 0) {
        memset(out, 0, 32);                  // never a key made of what was on the stack
    }
    mbedtls_md_free(&md);
}

void owl_port_random(uint8_t *out, size_t len)
{
    esp_fill_random(out, len);               // true random once the radio runs: HELLO comes after the WiFi
}
