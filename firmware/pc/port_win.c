// owl_port.h on Windows: AES-128-GCM, HMAC-SHA256 and random bytes from CNG
// (bcrypt.dll), which every Windows since 7 has.
#include <stdlib.h>
#include <string.h>
#include <windows.h>
#include <bcrypt.h>

#include "owl_port.h"

#pragma comment(lib, "bcrypt.lib")

static BCRYPT_ALG_HANDLE aes_gcm;
static BCRYPT_ALG_HANDLE hmac_sha256;

static void open_providers(void)
{
    if (aes_gcm == NULL) {
        BCryptOpenAlgorithmProvider(&aes_gcm, BCRYPT_AES_ALGORITHM, NULL, 0);
        BCryptSetProperty(aes_gcm, BCRYPT_CHAINING_MODE, (PUCHAR)BCRYPT_CHAIN_MODE_GCM, sizeof(BCRYPT_CHAIN_MODE_GCM), 0);
    }
    if (hmac_sha256 == NULL) {
        BCryptOpenAlgorithmProvider(&hmac_sha256, BCRYPT_SHA256_ALGORITHM, NULL, BCRYPT_ALG_HANDLE_HMAC_FLAG);
    }
}

static bool gcm(bool seal, const uint8_t key[16], const uint8_t nonce[12], const uint8_t *aad, size_t aad_len,
                uint8_t *data, size_t len, uint8_t *tag)
{
    open_providers();
    BCRYPT_KEY_HANDLE k = NULL;
    if (BCryptGenerateSymmetricKey(aes_gcm, &k, NULL, 0, (PUCHAR)key, 16, 0) != 0) {
        return false;
    }
    BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO info;
    BCRYPT_INIT_AUTH_MODE_INFO(info);
    info.pbNonce = (PUCHAR)nonce;
    info.cbNonce = 12;
    info.pbAuthData = (PUCHAR)aad;
    info.cbAuthData = (ULONG)aad_len;
    info.pbTag = tag;
    info.cbTag = 16;
    uint8_t *out = (uint8_t *)malloc(len > 0 ? len : 1);
    ULONG made = 0;
    NTSTATUS status;
    if (seal) {
        status = BCryptEncrypt(k, len > 0 ? data : NULL, (ULONG)len, &info, NULL, 0, len > 0 ? out : NULL, (ULONG)len, &made, 0);
    } else {
        status = BCryptDecrypt(k, len > 0 ? data : NULL, (ULONG)len, &info, NULL, 0, len > 0 ? out : NULL, (ULONG)len, &made, 0);
    }
    if (status == 0 && len > 0) {
        memcpy(data, out, len);
    }
    free(out);
    BCryptDestroyKey(k);
    return status == 0;
}

bool owl_port_seal(const uint8_t key[16], const uint8_t nonce[12], const uint8_t *aad, size_t aad_len,
                   uint8_t *data, size_t len, uint8_t tag[16])
{
    return gcm(true, key, nonce, aad, aad_len, data, len, tag);
}

bool owl_port_open(const uint8_t key[16], const uint8_t nonce[12], const uint8_t *aad, size_t aad_len,
                   uint8_t *data, size_t len, const uint8_t tag[16])
{
    uint8_t copy[16];
    memcpy(copy, tag, 16);
    return gcm(false, key, nonce, aad, aad_len, data, len, copy);
}

void owl_port_hmac(const uint8_t *key, size_t key_len, const uint8_t *a, size_t a_len,
                   const uint8_t *b, size_t b_len, uint8_t out[32])
{
    open_providers();
    BCRYPT_HASH_HANDLE h = NULL;
    BCryptCreateHash(hmac_sha256, &h, NULL, 0, (PUCHAR)key, (ULONG)key_len, 0);
    if (a_len > 0) {
        BCryptHashData(h, (PUCHAR)a, (ULONG)a_len, 0);
    }
    if (b_len > 0) {
        BCryptHashData(h, (PUCHAR)b, (ULONG)b_len, 0);
    }
    BCryptFinishHash(h, out, 32, 0);
    BCryptDestroyHash(h);
}

void owl_port_random(uint8_t *out, size_t len)
{
    BCryptGenRandom(NULL, out, (ULONG)len, BCRYPT_USE_SYSTEM_PREFERRED_RNG);
}
