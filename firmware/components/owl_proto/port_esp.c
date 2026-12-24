// owl_port.h on a board: AES-128-GCM, HMAC-SHA256, SHA-256 and the ECDSA check from mbedTLS (ESP-IDF's,
// with the chip's AES, SHA and ECC under it where it has them), random bytes from the chip's generator.
// The PC board's twin is firmware/pc/port_win.c.
#include <string.h>

#include "esp_random.h"
#include "mbedtls/ecdsa.h"
#include "mbedtls/ecp.h"
#include "mbedtls/gcm.h"
#include "mbedtls/md.h"
#include "mbedtls/sha256.h"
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

void owl_port_sha256(const uint8_t *data, size_t len, uint8_t out[32])
{
    if (mbedtls_sha256(data, len, out, 0) != 0) {
        memset(out, 0, 32);
    }
}

static mbedtls_sha256_context s_sha;         // the one hash in parts: a firmware coming over the air

void owl_port_sha256_begin(void)
{
    mbedtls_sha256_init(&s_sha);
    mbedtls_sha256_starts(&s_sha, 0);
}

void owl_port_sha256_add(const uint8_t *data, size_t len)
{
    mbedtls_sha256_update(&s_sha, data, len);
}

void owl_port_sha256_end(uint8_t out[32])
{
    if (mbedtls_sha256_finish(&s_sha, out) != 0) {
        memset(out, 0, 32);                  // a digest no signature holds for
    }
    mbedtls_sha256_free(&s_sha);
}

bool owl_port_verify(const uint8_t key[65], const uint8_t digest[32], const uint8_t signature[64])
{
    mbedtls_ecp_group group;
    mbedtls_ecp_point q;
    mbedtls_mpi r;
    mbedtls_mpi s;
    mbedtls_ecp_group_init(&group);
    mbedtls_ecp_point_init(&q);
    mbedtls_mpi_init(&r);
    mbedtls_mpi_init(&s);
    // the key must be a point on the curve before anything is checked with it
    bool ok = key[0] == 0x04 && mbedtls_ecp_group_load(&group, MBEDTLS_ECP_DP_SECP256R1) == 0 &&
              mbedtls_ecp_point_read_binary(&group, &q, key, 65) == 0 && mbedtls_ecp_check_pubkey(&group, &q) == 0 &&
              mbedtls_mpi_read_binary(&r, signature, 32) == 0 && mbedtls_mpi_read_binary(&s, signature + 32, 32) == 0 &&
              mbedtls_ecdsa_verify(&group, digest, 32, &q, &r, &s) == 0;
    mbedtls_mpi_free(&s);
    mbedtls_mpi_free(&r);
    mbedtls_ecp_point_free(&q);
    mbedtls_ecp_group_free(&group);
    return ok;
}
