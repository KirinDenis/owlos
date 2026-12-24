// The OWLOS firmware (docs/ARCHITECTURE.md): one firmware for every board. A board knows only its WiFi and
// its server - the setup line, given over the USB cable; what it runs - sensors, actuators, displays and
// their pins - is the wiring the server sends, as a person set it in the panel. The owl task owns the
// protocol's link (owl_proto), the devices and the displays, and does it all in turn: nothing is shared. A
// firmware built with screens of its own (built.c) draws those displays itself. A new firmware comes over
// the air from the server into the other app slot, signed by its signer, and runs on trial until it
// reaches its server (docs/PROTOCOL.md 12).
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "board.h"
#include "build_id.h"
#include "esp_chip_info.h"
#include "esp_log.h"
#include "esp_mac.h"
#include "esp_ota_ops.h"
#include "esp_system.h"
#include "esp_task_wdt.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "owl_crc.h"
#include "sdkconfig.h"
#include "soc/soc_caps.h"

#if SOC_TEMP_SENSOR_SUPPORTED
#include "driver/temperature_sensor.h"
static temperature_sensor_handle_t s_tsens;
#endif

static const char *TAG = "owlos";

/** A firmware that came over the air goes back to the one before unless it reaches its server in this long. */
#define TRIAL_MS (5u * 60u * 1000u)

owl_status status;

static owl_link link_;
static owl_node node;
static uint8_t s_datagram[OWL_MAX_PACKET + 64];
static char s_mac[13];
static char s_board[48];
static volatile bool s_setup_changed;
/* a wiring being read - a new one from the server, or the kept one at boot - before it runs: only the owl
   task reads one, and one at a time */
static owl_wiring s_fresh;
/* a firmware coming over the air, into the slot it does not run from */
static const esp_partition_t *s_slot;
static esp_ota_handle_t s_ota;
static bool s_ota_on;
/* this firmware came over the air and has not reached its server yet */
static bool s_on_trial;

const char *board_chip(void)
{
    return CONFIG_IDF_TARGET;               // "esp32", "esp32s3": the catalog's own names for the chips
}

const char *board_mac(void)
{
    return s_mac;
}

void owl_setup_changed(void)
{
    s_setup_changed = true;
}

static uint64_t now_ms(void)
{
    return (uint64_t)(esp_timer_get_time() / 1000);
}

static int16_t chip_temperature(void)
{
#if SOC_TEMP_SENSOR_SUPPORTED
    float c;
    if (s_tsens != NULL && temperature_sensor_get_celsius(s_tsens, &c) == ESP_OK) {
        return (int16_t)lroundf(c * 10.0f);
    }
#endif
    return -32768;                          // the classic ESP32 has no sensor ESP-IDF reads
}

/* -- the link's hooks ---------------------------------------------------------------------------------- */

static void send_packet(void *ctx, const uint8_t *packet, size_t len)
{
    (void)ctx;
    net_send(packet, len);
}

static void health(void *ctx, owl_health *h)
{
    (void)ctx;
    h->uptime = (uint32_t)(esp_timer_get_time() / 1000000);
    h->heap = esp_get_free_heap_size();
    h->heap_min = esp_get_minimum_free_heap_size();
    net_health(h);
    h->temp = chip_temperature();
}

static void said(void *ctx, const char *what)
{
    (void)ctx;
    ESP_LOGI(TAG, "%s", what);
}

static void wish(void *ctx, int value)
{
    (void)ctx;
    devices_wish(&node, value);
}

/* a wiring to run now: the old devices stop, the new ones start, the link says so */
static void run_wiring(const owl_wiring *w, uint32_t crc)
{
    screens_stop();
    devices_stop(&node);
    node.wiring = *w;
    owl_node_build(&node);
    devices_start(&node);
    screens_start(&node);
    link_.wiring_crc = node.wiring.count == 0 ? 0 : crc;
    uint8_t displays[OWL_MAX_DISPLAYS];
    int n = owl_node_displays(&node, displays, OWL_MAX_DISPLAYS);
    owl_link_displays(&link_, displays, n);
    built_wiring(&node, &link_);
    status.devices = (uint8_t)node.wiring.count;
    ESP_LOGI(TAG, "wiring: %d devices", node.wiring.count);
}

static uint8_t keep_wiring(void *ctx, const uint8_t *bytes, size_t len, uint32_t crc)
{
    (void)ctx;
    if (!owl_wiring_decode(bytes, len, &s_fresh)) {
        return OWL_DONE_UNUSABLE;
    }
    if (!store_wiring_set(bytes, len)) {
        return OWL_DONE_UNUSABLE;           // kept means kept across a restart: the server sends it again
    }
    run_wiring(&s_fresh, crc);
    return OWL_DONE_KEPT;
}

static bool frame_begin(void *ctx, uint8_t device, uint32_t *pixels)
{
    (void)ctx;
    built_frame(device);                    // the server draws this display from now on
    return screens_frame_begin(&node, device, pixels);
}

static void frame_pixels(void *ctx, uint8_t device, const uint16_t *px, size_t n)
{
    (void)ctx;
    screens_frame_pixels(device, px, n);
}

static void frame_end(void *ctx, uint8_t device, bool kept)
{
    (void)ctx;
    screens_frame_end(device, kept);
}

static uint8_t keep_screen(void *ctx, uint8_t device, const uint8_t *bytes, size_t len, uint32_t crc)
{
    (void)ctx;
    (void)crc;
    return built_settings(device, bytes, len);
}

static uint8_t keep_values(void *ctx, uint8_t device, const uint8_t *bytes, size_t len)
{
    (void)ctx;
    return built_values(&link_, device, bytes, len, now_ms());
}

static uint8_t keep_histories(void *ctx, uint8_t device, const uint8_t *bytes, size_t len)
{
    (void)ctx;
    return built_histories(device, bytes, len);
}

static void restart(void *ctx)
{
    (void)ctx;
    vTaskDelay(pdMS_TO_TICKS(200));         // the ACK is on its way out first
    esp_restart();
}

/* -- a firmware over the air (docs/PROTOCOL.md 12): the link checks its signature, these its slot --------- */

/* a firmware on trial reached its server: it stays (ESP-IDF's rollback is called off) */
static void trial_passed(void)
{
    esp_ota_mark_app_valid_cancel_rollback();
    s_on_trial = false;
    ESP_LOGI(TAG, "the new firmware reached its server: it stays");
}

static bool firmware_begin(void *ctx, uint32_t size)
{
    (void)ctx;
    if (s_on_trial) {
        trial_passed();                     // a START comes in a session: it reached its server
    }
    if (s_ota_on) {
        esp_ota_abort(s_ota);
        s_ota_on = false;
    }
    s_slot = esp_ota_get_next_update_partition(NULL);
    if (s_slot == NULL || size > s_slot->size) {
        ESP_LOGW(TAG, "a firmware of %u bytes: no slot holds it", (unsigned)size);
        return false;
    }
    // erased as it is written, a sector at a time: an erase of the whole slot first would hold the link for seconds
    esp_err_t e = esp_ota_begin(s_slot, OTA_WITH_SEQUENTIAL_WRITES, &s_ota);
    if (e != ESP_OK) {
        ESP_LOGW(TAG, "the slot %s does not open: %s", s_slot->label, esp_err_to_name(e));
        return false;
    }
    s_ota_on = true;
    ESP_LOGI(TAG, "a firmware of %u bytes comes over the air, into %s", (unsigned)size, s_slot->label);
    return true;
}

static bool firmware_write(void *ctx, const uint8_t *bytes, size_t len)
{
    (void)ctx;
    return s_ota_on && esp_ota_write(s_ota, bytes, len) == ESP_OK;
}

static uint8_t firmware_end(void *ctx, bool keep)
{
    (void)ctx;
    if (!s_ota_on) {
        return OWL_DONE_UNUSABLE;
    }
    s_ota_on = false;
    if (!keep) {
        esp_ota_abort(s_ota);
        return OWL_DONE_UNUSABLE;
    }
    // the chip's loader checks it is an app for this chip, whole by its own hash; then it starts next
    esp_err_t e = esp_ota_end(s_ota);
    if (e == ESP_OK) {
        e = esp_ota_set_boot_partition(s_slot);
    }
    if (e != ESP_OK) {
        ESP_LOGW(TAG, "the new firmware is not an app it runs: %s", esp_err_to_name(e));
        return OWL_DONE_UNUSABLE;
    }
    ESP_LOGI(TAG, "the new firmware is in %s and starts next", s_slot->label);
    return OWL_DONE_KEPT;
}

/* a firmware on trial: it stays once it reaches its server; if TRIAL_MS passes first it goes back to the one
   before. A restart on trial goes back as well: ESP-IDF's rollback, in the bootloader. */
static void trial_tick(uint64_t now)
{
    if (link_.stage == OWL_LINK_SESSION) {
        trial_passed();
    } else if (now >= TRIAL_MS) {
        ESP_LOGE(TAG, "the new firmware did not reach its server in %u minutes: back to the one before", TRIAL_MS / 60000u);
        esp_ota_mark_app_invalid_rollback_and_reboot();
        // it returned: there is no firmware before it to go back to
        ESP_LOGE(TAG, "no firmware to go back to: this one stays");
        esp_ota_mark_app_valid_cancel_rollback();
        s_on_trial = false;
    }
}

/* -- the owl task ---------------------------------------------------------------------------------------- */

/* the setup line and the signer kept in NVS, into the link: HELLO starts once the network is there */
static bool take_setup(uint64_t now)
{
    store_signer_get(link_.signer);         // zeros when none: it takes no firmware over the air
    owl_setup s;
    if (!store_setup_get(&s)) {
        status.setup = false;
        return false;
    }
    if (link_.stage == OWL_LINK_SESSION) {
        owl_link_bye(&link_, now);          // the old server hears goodbye, with the old keys
    }
    memcpy(link_.id, s.id, OWL_ID);
    memcpy(link_.secret, s.secret, OWL_SECRET);
    owl_id_text(s.id, status.id);
    _Static_assert(sizeof status.host == sizeof s.host, "the status shows the whole host");
    memcpy(status.host, s.host, sizeof status.host);
    status.host[sizeof status.host - 1] = 0;
    status.port = s.port;
    net_server(s.host, s.port);
    memset(&s, 0, sizeof s);
    status.setup = true;
    link_.stage = OWL_LINK_OFF;
    return true;
}

static void owl_task(void *arg)
{
    (void)arg;
    ESP_ERROR_CHECK(esp_task_wdt_add(NULL));

    /* the wiring it ran before the restart: its devices run at once, before the server is even heard */
    uint8_t *kept = malloc(OWL_WIRING_MAX);         // only for the boot: the room goes back to the heap
    size_t kept_len = 0;
    if (kept != NULL) {
        kept_len = store_wiring_get(kept, OWL_WIRING_MAX);
    } else {
        ESP_LOGW(TAG, "no room to read the kept wiring: the server sends it");
    }
    if (kept_len > 0 && owl_wiring_decode(kept, kept_len, &s_fresh)) {
        uint32_t crc = owl_crc32(0, kept, kept_len);
        run_wiring(&s_fresh, crc);
        link_.wiring_bytes_crc = crc;
    } else {
        owl_node_build(&node);
    }
    free(kept);

    take_setup(now_ms());
    bool was_ready = false;
    uint8_t was_stage = OWL_LINK_OFF;
    for (;;) {
        esp_task_wdt_reset();
        uint64_t now = now_ms();
        if (s_setup_changed) {
            s_setup_changed = false;
            take_setup(now);
            was_ready = false;
        }
        bool ready = net_ready();
        if (ready && !was_ready && status.setup && link_.stage != OWL_LINK_SESSION && link_.stage != OWL_LINK_WAIT) {
            owl_link_start(&link_, now);    // the network is there: HELLO now, not at the next round
        }
        was_ready = ready;

        int n = net_receive(s_datagram, sizeof s_datagram, 10);
        now = now_ms();
        if (n > 0) {
            owl_link_packet(&link_, s_datagram, (size_t)n, now);
        }
        devices_tick(&node, now, link_.stage == OWL_LINK_SESSION);
        if (status.setup && link_.stage != OWL_LINK_OFF) {
            owl_link_tick(&link_, now);
        }
        built_tick(&node, &link_, now);
        if (s_on_trial) {
            trial_tick(now);
        }
        if (was_stage == OWL_LINK_SESSION && link_.stage != OWL_LINK_SESSION) {
            net_look_again();               // the server was lost: maybe it moved
        }
        was_stage = link_.stage;
        status.stage = link_.stage;
        status.error = link_.last_error;
    }
}

void app_main(void)
{
    store_init();
    uint8_t mac[6];
    esp_read_mac(mac, ESP_MAC_WIFI_STA);
    snprintf(s_mac, sizeof s_mac, "%02x%02x%02x%02x%02x%02x", mac[0], mac[1], mac[2], mac[3], mac[4], mac[5]);
    esp_chip_info_t chip;
    esp_chip_info(&chip);
    snprintf(s_board, sizeof s_board, "%s rev %d.%d", CONFIG_IDF_TARGET, chip.revision / 100, chip.revision % 100);
#if SOC_TEMP_SENSOR_SUPPORTED
    temperature_sensor_config_t tsens = TEMPERATURE_SENSOR_CONFIG_DEFAULT(-10, 80);
    if (temperature_sensor_install(&tsens, &s_tsens) == ESP_OK) {
        temperature_sensor_enable(s_tsens);
    } else {
        s_tsens = NULL;
    }
#endif

    owl_link_init(&link_);
    link_.chip = CONFIG_IDF_TARGET;
    link_.firmware = OWL_FIRMWARE;
    link_.board = s_board;
    memcpy(link_.mac, mac, 6);
    link_.boot = store_next_boot();
    link_.reset = (uint8_t)esp_reset_reason();
    link_.values = &node.values;
    link_.hooks.send = send_packet;
    link_.hooks.health = health;
    link_.hooks.said = said;
    link_.hooks.wish = wish;
    link_.hooks.wiring = keep_wiring;
    link_.hooks.frame_begin = frame_begin;
    link_.hooks.frame_pixels = frame_pixels;
    link_.hooks.frame_end = frame_end;
    link_.hooks.restart = restart;
    if (esp_ota_get_next_update_partition(NULL) != NULL) {
        link_.hooks.firmware_begin = firmware_begin;    // a second app slot: it takes firmware over the air
        link_.hooks.firmware_write = firmware_write;
        link_.hooks.firmware_end = firmware_end;
    }
    const esp_partition_t *running = esp_ota_get_running_partition();
    esp_ota_img_states_t state;
    s_on_trial = running != NULL && esp_ota_get_state_partition(running, &state) == ESP_OK && state == ESP_OTA_IMG_PENDING_VERIFY;
    built_start(&link_);
    if (link_.built_count > 0) {
        link_.hooks.screen = keep_screen;
        link_.hooks.screen_values = keep_values;
        link_.hooks.screen_histories = keep_histories;
    }
    ESP_LOGI(TAG, "OWLOS %s on %s, start %u", OWL_FIRMWARE, s_board, (unsigned)link_.boot);
    if (s_on_trial) {
        ESP_LOGW(TAG, "this firmware came over the air: on trial until it reaches its server, %u minutes at most", TRIAL_MS / 60000u);
    }

    net_start();
    xTaskCreate(owl_task, "owl", 8192, NULL, 5, NULL);
    console_start();                        // last: its READY says everything a SET needs runs already
}
