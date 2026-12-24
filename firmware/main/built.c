// The screens this firmware draws itself (docs/ARCHITECTURE.md 11.2, 11.4; docs/PROTOCOL.md 8). Their
// layouts are built in - built/built_screens.h holds none, the server's build.h the ones of one controller
// (BUILD.BAT, OWL_BUILT) - and their settings come from the server as the wiring does, kept in NVS across a
// restart. A display with one draws itself from the controller's own values as they change, with no
// network; its other values and its histories come from the server (docs/PROTOCOL.md 8.2, 8.3), kept in
// memory only. A frame from the server for it - its screen was laid out again since this build - and the
// server draws it, until settings come again. Built with no screens, none of this is in the firmware, nor
// the letters it draws with.
#include "board.h"
#include "built_screens.h"

#if OWL_BUILT_SCREENS > 0

#include <stdlib.h>
#include <string.h>

#include "esp_log.h"
#include "owl_built.h"

static const char *TAG = "built";

#define WORK_PIXELS 3840                     // one strip: 8 rows of 480, 16 of 240; 15 KB + 7.5 KB while it draws
#define TURN_MS 1000                         // how often a screen looks whether what it shows changed

static owl_built_run s_runs[OWL_BUILT_SCREENS];
static int s_count;
static owl_built_frame s_frame;              // one picture at a time: the owl task's, never on its stack
static uint64_t s_next;

/* the server's time, as the link keeps it since it came: Unix ms; OWL_NO_TIME before */
static int64_t utc_of(const owl_link *l, uint64_t now)
{
    return l->server_ms != 0 ? (int64_t)(l->server_ms + (now - l->server_ms_at)) : OWL_NO_TIME;
}

void built_start(owl_link *l)
{
    uint8_t *kept = malloc(OWL_SCREEN_SETTINGS_MAX);
    s_count = 0;
    for (int i = 0; i < OWL_BUILT_SCREENS; i++) {
        owl_built_run *r = &s_runs[s_count];
        if (!owl_built_from(&r->screen, OWL_BUILT[i], OWL_BUILT_SIZE[i])) {
            ESP_LOGE(TAG, "screen %d of this build does not read: left out", i);
            continue;
        }
        r->place = -1;
        /* the settings the server sent last, when they are this layout's: else the build's own */
        size_t n = kept != NULL ? store_screen_get(i, kept, OWL_SCREEN_SETTINGS_MAX) : 0;
        if (n > 0 && owl_built_settings(&r->screen, kept, n) != OWL_DONE_KEPT) {
            ESP_LOGW(TAG, "%s: the settings kept are another layout's, the build's run", r->screen.device);
        }
        l->built_device[s_count] = r->screen.device;
        l->built_key[s_count] = r->screen.key;
        ESP_LOGI(TAG, "%s draws itself: %d tiles, key %08x", r->screen.device, r->screen.tile_n, (unsigned)r->screen.key);
        s_count++;
    }
    l->built_count = s_count;
    free(kept);
}

void built_wiring(owl_node *n, owl_link *l)
{
    owl_built_wire(s_runs, s_count, n);
    for (int i = 0; i < s_count; i++) {
        if (s_runs[i].place >= 0) {
            owl_link_display_shows(l, (uint8_t)s_runs[i].place, s_runs[i].screen.settings_crc);
        }
    }
    s_next = 0;
}

uint8_t built_settings(uint8_t device, const uint8_t *bytes, size_t len)
{
    owl_built_run *r = owl_built_of(s_runs, s_count, device);
    if (r == NULL) {
        return OWL_DONE_UNUSABLE;            // a display this build has no screen for
    }
    uint8_t result = owl_built_settings(&r->screen, bytes, len);
    if (result != OWL_DONE_KEPT) {
        return result;
    }
    /* not kept across a restart is no reason to refuse them: the PING says what runs, and after a restart
       the server sends them again */
    store_screen_set((int)(r - s_runs), bytes, len);
    owl_built_forget(r);                     // what came for the settings before: the server sends it again
    r->itself = true;
    r->again = true;
    s_next = 0;
    return OWL_DONE_KEPT;
}

uint8_t built_values(const owl_link *l, uint8_t device, const uint8_t *bytes, size_t len, uint64_t now)
{
    owl_built_run *r = owl_built_of(s_runs, s_count, device);
    if (r == NULL || !r->itself) {
        return OWL_DONE_UNUSABLE;            // a display it does not draw itself now
    }
    const uint8_t result = owl_built_take_values(r, bytes, len, utc_of(l, now));
    s_next = result == OWL_DONE_KEPT ? 0 : s_next;
    return result;
}

uint8_t built_histories(uint8_t device, const uint8_t *bytes, size_t len)
{
    owl_built_run *r = owl_built_of(s_runs, s_count, device);
    if (r == NULL || !r->itself) {
        return OWL_DONE_UNUSABLE;
    }
    const uint8_t result = owl_built_take_histories(r, bytes, len);
    s_next = result == OWL_DONE_KEPT ? 0 : s_next;
    return result;
}

void built_frame(uint8_t device)
{
    owl_built_run *r = owl_built_of(s_runs, s_count, device);
    if (r != NULL && r->itself) {
        r->itself = false;
        owl_built_forget(r);
        ESP_LOGI(TAG, "%s: the server draws it now", r->screen.device);
    }
}

static void put(void *ctx, const uint16_t *px, size_t n)
{
    screens_frame_pixels((uint8_t)(intptr_t)ctx, px, n);
}

void built_tick(owl_node *n, const owl_link *l, uint64_t now)
{
    if (s_count == 0 || now < s_next) {
        return;
    }
    s_next = now + TURN_MS;
    int32_t ages[OWL_MAX_DEVICES];
    for (int d = 0; d < n->wiring.count; d++) {
        ages[d] = devices_age(d, now);
    }
    const bool online = l->stage == OWL_LINK_SESSION;
    for (int i = 0; i < s_count; i++) {
        owl_built_run *r = &s_runs[i];
        int w;
        int h;
        if (!r->itself || r->place < 0 || !owl_node_display_size(n, r->place, &w, &h)) {
            continue;
        }
        const int64_t utc = utc_of(l, now);
        s_frame.picture.w = w;
        s_frame.picture.h = h;
        s_frame.picture.round = n->driver[r->place]->round != 0;
        s_frame.picture.mono = n->driver[r->place]->mono != 0;
        if (!owl_built_due(r, n, ages, utc, online, &s_frame)) {
            continue;
        }
        uint32_t pixels;
        uint32_t *work = malloc(WORK_PIXELS * sizeof(uint32_t));
        uint16_t *out = malloc(WORK_PIXELS * sizeof(uint16_t));
        if (work != NULL && out != NULL && screens_frame_begin(n, (uint8_t)r->place, &pixels)) {
            owl_built_draw(&s_frame.picture, work, out, WORK_PIXELS, put, (void *)(intptr_t)r->place);
            screens_frame_end((uint8_t)r->place, true);
            r->signature = s_frame.signature;
            r->again = false;
        } else if (work == NULL || out == NULL) {
            ESP_LOGW(TAG, "%s: no room to draw it now", r->screen.device);
        }
        free(work);
        free(out);
    }
}

#else

void built_start(owl_link *l)
{
    (void)l;
}

void built_wiring(owl_node *n, owl_link *l)
{
    (void)n;
    (void)l;
}

uint8_t built_settings(uint8_t device, const uint8_t *bytes, size_t len)
{
    (void)device;
    (void)bytes;
    (void)len;
    return OWL_DONE_UNUSABLE;
}

uint8_t built_values(const owl_link *l, uint8_t device, const uint8_t *bytes, size_t len, uint64_t now)
{
    (void)l;
    (void)device;
    (void)bytes;
    (void)len;
    (void)now;
    return OWL_DONE_UNUSABLE;
}

uint8_t built_histories(uint8_t device, const uint8_t *bytes, size_t len)
{
    (void)device;
    (void)bytes;
    (void)len;
    return OWL_DONE_UNUSABLE;
}

void built_frame(uint8_t device)
{
    (void)device;
}

void built_tick(owl_node *n, const owl_link *l, uint64_t now)
{
    (void)n;
    (void)l;
    (void)now;
}

#endif
