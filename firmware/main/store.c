// What a board keeps across a restart, in NVS: the setup line (its key to the server), the WiFi it joins,
// the signer whose firmware it takes over the air (docs/PROTOCOL.md 12) and the wiring it runs. Each on a key of its own, so one that grows never takes the others with it.
// Nothing here is ever printed: the secret and the WiFi's password stay in this file's keys.
#include <stdio.h>
#include <string.h>

#include "board.h"
#include "esp_log.h"
#include "nvs.h"
#include "nvs_flash.h"

static const char *TAG = "store";
static const char *SPACE = "owlos";

bool store_init(void)
{
    esp_err_t e = nvs_flash_init();
    if (e == ESP_ERR_NVS_NO_FREE_PAGES || e == ESP_ERR_NVS_NEW_VERSION_FOUND) {
        ESP_LOGW(TAG, "NVS was full or of another version: erased");
        nvs_flash_erase();
        e = nvs_flash_init();
    }
    return e == ESP_OK;
}

static bool open(nvs_open_mode_t mode, nvs_handle_t *h)
{
    return nvs_open(SPACE, mode, h) == ESP_OK;
}

uint32_t store_next_boot(void)
{
    nvs_handle_t h;
    uint32_t boot = 0;
    if (open(NVS_READWRITE, &h)) {
        nvs_get_u32(h, "boot", &boot);
        boot++;
        nvs_set_u32(h, "boot", boot);
        nvs_commit(h);
        nvs_close(h);
    }
    return boot;
}

/* the setup line as its parts: host, port, id, secret */
typedef struct {
    char host[254];
    uint16_t port;
    uint8_t id[OWL_ID];
    uint8_t secret[OWL_SECRET];
} kept_setup;

bool store_setup_get(owl_setup *s)
{
    nvs_handle_t h;
    kept_setup k;
    size_t len = sizeof k;
    bool ok = false;
    if (open(NVS_READONLY, &h)) {
        ok = nvs_get_blob(h, "setup", &k, &len) == ESP_OK && len == sizeof k && k.port != 0;
        nvs_close(h);
    }
    if (ok) {
        memcpy(s->host, k.host, sizeof s->host);
        s->host[sizeof s->host - 1] = 0;
        s->port = k.port;
        memcpy(s->id, k.id, OWL_ID);
        memcpy(s->secret, k.secret, OWL_SECRET);
    }
    memset(&k, 0, sizeof k);
    return ok;
}

bool store_setup_set(const owl_setup *s)
{
    kept_setup k;
    memset(&k, 0, sizeof k);
    memcpy(k.host, s->host, sizeof k.host);         // both as long as a host can be
    k.host[sizeof k.host - 1] = 0;
    k.port = s->port;
    memcpy(k.id, s->id, OWL_ID);
    memcpy(k.secret, s->secret, OWL_SECRET);
    nvs_handle_t h;
    bool ok = false;
    if (open(NVS_READWRITE, &h)) {
        ok = nvs_set_blob(h, "setup", &k, sizeof k) == ESP_OK && nvs_commit(h) == ESP_OK;
        nvs_close(h);
    }
    memset(&k, 0, sizeof k);
    return ok;
}

bool store_wifi_get(char ssid[33], char pass[65])
{
    nvs_handle_t h;
    size_t a = 33;
    size_t b = 65;
    bool ok = false;
    ssid[0] = 0;
    pass[0] = 0;
    if (open(NVS_READONLY, &h)) {
        ok = nvs_get_str(h, "ssid", ssid, &a) == ESP_OK;
        if (ok && nvs_get_str(h, "pass", pass, &b) != ESP_OK) {
            pass[0] = 0;                     // an open network
        }
        nvs_close(h);
    }
    return ok && ssid[0] != 0;
}

bool store_wifi_set(const char *ssid, const char *pass)
{
    nvs_handle_t h;
    bool ok = false;
    if (open(NVS_READWRITE, &h)) {
        ok = nvs_set_str(h, "ssid", ssid) == ESP_OK && nvs_set_str(h, "pass", pass) == ESP_OK && nvs_commit(h) == ESP_OK;
        nvs_close(h);
    }
    return ok;
}

size_t store_wiring_get(uint8_t *buf, size_t cap)
{
    nvs_handle_t h;
    size_t len = cap;
    bool ok = false;
    if (open(NVS_READONLY, &h)) {
        ok = nvs_get_blob(h, "wiring", buf, &len) == ESP_OK;
        nvs_close(h);
    }
    return ok ? len : 0;
}

bool store_wiring_set(const uint8_t *bytes, size_t len)
{
    nvs_handle_t h;
    bool ok = false;
    if (open(NVS_READWRITE, &h)) {
        ok = nvs_set_blob(h, "wiring", bytes, len) == ESP_OK && nvs_commit(h) == ESP_OK;
        nvs_close(h);
    }
    if (!ok) {
        ESP_LOGE(TAG, "the wiring (%u bytes) could not be kept", (unsigned)len);
    }
    return ok;
}

/* a built screen's settings, by its place in the build: "screen0" ... */
static void screen_key(int screen, char key[12])
{
    snprintf(key, 12, "screen%d", screen);
}

size_t store_screen_get(int screen, uint8_t *buf, size_t cap)
{
    char key[12];
    screen_key(screen, key);
    nvs_handle_t h;
    size_t len = cap;
    bool ok = false;
    if (open(NVS_READONLY, &h)) {
        ok = nvs_get_blob(h, key, buf, &len) == ESP_OK;
        nvs_close(h);
    }
    return ok ? len : 0;
}

bool store_screen_set(int screen, const uint8_t *bytes, size_t len)
{
    char key[12];
    screen_key(screen, key);
    nvs_handle_t h;
    bool ok = false;
    if (open(NVS_READWRITE, &h)) {
        ok = nvs_set_blob(h, key, bytes, len) == ESP_OK && nvs_commit(h) == ESP_OK;
        nvs_close(h);
    }
    if (!ok) {
        ESP_LOGE(TAG, "the settings of screen %d (%u bytes) could not be kept", screen, (unsigned)len);
    }
    return ok;
}

bool store_signer_get(uint8_t signer[OWL_SIGNER])
{
    nvs_handle_t h;
    size_t len = OWL_SIGNER;
    bool ok = false;
    if (open(NVS_READONLY, &h)) {
        ok = nvs_get_blob(h, "signer", signer, &len) == ESP_OK && len == OWL_SIGNER;
        nvs_close(h);
    }
    if (!ok) {
        memset(signer, 0, OWL_SIGNER);
    }
    return ok;
}

bool store_signer_set(const uint8_t signer[OWL_SIGNER])
{
    nvs_handle_t h;
    bool ok = false;
    if (open(NVS_READWRITE, &h)) {
        ok = nvs_set_blob(h, "signer", signer, OWL_SIGNER) == ESP_OK && nvs_commit(h) == ESP_OK;
        nvs_close(h);
    }
    return ok;
}

void store_forget(void)
{
    nvs_handle_t h;
    if (open(NVS_READWRITE, &h)) {
        nvs_erase_key(h, "setup");
        nvs_erase_key(h, "ssid");
        nvs_erase_key(h, "pass");
        nvs_erase_key(h, "signer");
        nvs_erase_key(h, "wiring");
        for (int i = 0; i < OWL_MAX_DISPLAYS; i++) {
            char key[12];
            screen_key(i, key);
            nvs_erase_key(h, key);
        }
        nvs_commit(h);
        nvs_close(h);
    }
}
