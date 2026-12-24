/* the ESP32 target: the scene on the board's own screen, its touch as the finger.
 *
 *   a frame: scene_frame(now), then the strips from the top down. each is drawn into a small
 *   0x00RRGGBB buffer, dithered to RGB565 and sent by DMA while the next one is drawn. on the
 *   two-core ESP32 the second core draws the lower half of every strip at the same time: a strip
 *   only reads what scene_frame left, so two may be drawn at once
 *   the touch: read after every strip, so a quick tap is not lost between two frames, and handed
 *   to the scene between frames, never while strips draw. the chip's numbers go through the
 *   alignment (align.c) into scene_touch. the alignment runs by itself on the first start, and
 *   again when BOOT is held 2 s
 *   BOOT pressed on the CYD: the next of its three screen start-ups, for a board that shows wrong
 *   colours or stands on its head. what was picked is kept in NVS
 *   every 5 s the log says the frames a second and where the time went */
#include <stdio.h>
#include <string.h>
#include "board.h"
#include "scene.h"
#include "lcd.h"
#include "touch.h"
#include "align.h"
#include "driver/gpio.h"
#include "esp_heap_caps.h"
#include "esp_log.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "freertos/task.h"
#include "nvs_flash.h"
#include "nvs.h"

static const char *TAG = "main";

#define LONG_PRESS_MS 2000

static uint32_t *s_px;                /* the strip being drawn, GFX_W * STRIP_ROWS */
static align_t   s_align;             /* the touch chip's numbers to the screen's pixels */
static int       s_screen;            /* the screen start-up in use */

static uint32_t now_ms(void)
{
    return (uint32_t)(esp_timer_get_time() / 1000);
}

/* --- what the board remembers: NVS, its own space --- */

static int load(const char *key, void *v, size_t n)
{
    nvs_handle_t h;
    if (nvs_open("gfx3", NVS_READONLY, &h) != ESP_OK) {
        return 0;
    }
    size_t len = n;
    int ok = nvs_get_blob(h, key, v, &len) == ESP_OK && len == n;
    nvs_close(h);
    return ok;
}

static void save(const char *key, const void *v, size_t n)
{
    nvs_handle_t h;
    if (nvs_open("gfx3", NVS_READWRITE, &h) != ESP_OK) {
        return;
    }
    nvs_set_blob(h, key, v, n);
    nvs_commit(h);
    nvs_close(h);
}

/* --- a strip: the scene, and the alignment's veil over it while it runs --- */

static void draw_part(canvas_t *cv)
{
    scene_strip(cv);
    align_strip(cv);
}

#if !CONFIG_FREERTOS_UNICORE
/* the second core: told which rows to draw, draws them, says it is done */
static SemaphoreHandle_t s_go, s_back;
static canvas_t s_lower;

static void helper(void *arg)
{
    (void)arg;
    for (;;) {
        xSemaphoreTake(s_go, portMAX_DELAY);
        draw_part(&s_lower);
        xSemaphoreGive(s_back);
    }
}
#endif

static void draw_strip(canvas_t *cv)
{
#if !CONFIG_FREERTOS_UNICORE
    const int top = cv->h / 2;
    s_lower = (canvas_t){ cv->px + top * GFX_W, cv->y0 + top, cv->h - top };
    xSemaphoreGive(s_go);
    canvas_t upper = { cv->px, cv->y0, top };
    draw_part(&upper);
    xSemaphoreTake(s_back, portMAX_DELAY);
#else
    draw_part(cv);
#endif
}

/* --- BOOT and the finger --- */

static void button(uint32_t now)
{
    static int held, long_done;
    static uint32_t since;
    const int down = gpio_get_level(PIN_BUTTON) == 0;
    if (down && !held) {
        held = 1;
        long_done = 0;
        since = now;
    } else if (down && !long_done && now - since >= LONG_PRESS_MS) {
        long_done = 1;
        ESP_LOGI(TAG, "aligning the touch");
        align_start();
    } else if (!down && held) {
        held = 0;
        if (!long_done && now - since >= 30 && lcd_profiles() > 1) {   /* a press, not a bounce */
            s_screen = (s_screen + 1) % lcd_profiles();
            lcd_profile(s_screen);
            const uint8_t b = (uint8_t)s_screen;
            save("screen", &b, 1);
        }
    }
}

/* the touch as read between strips, in order, waiting for the frame's end */
typedef struct {
    int down, rx, ry;
    uint32_t at;
} sample_t;
#define MAX_SAMPLES 32
static sample_t s_q[MAX_SAMPLES];
static int s_nq;

static void sample(void)
{
    if (s_nq < MAX_SAMPLES) {
        sample_t *s = &s_q[s_nq++];
        s->down = tp_read(&s->rx, &s->ry);
        s->at = now_ms();
    }
}

/* between frames: every sample, in the order it was read, to the alignment or to the scene. a tap
 * that came and went inside one frame still reaches the scene as a press and a lift */
static void hand_over(void)
{
    static int was;
    static int last_x, last_y;
    for (int i = 0; i < s_nq; i++) {
        const sample_t *s = &s_q[i];
        if (align_active()) {
            align_t a;
            if (align_touch(s->down, s->rx, s->ry, s->at, &a)) {
                s_align = a;
                save("align", &s_align, sizeof s_align);
                ESP_LOGI(TAG, "touch aligned");
            }
            was = 0;
        } else if (s->down) {
            int x, y;
            align_apply(&s_align, s->rx, s->ry, &x, &y);
            last_x = x < 0 ? 0 : (x >= GFX_W ? GFX_W - 1 : x);
            last_y = y < 0 ? 0 : (y >= GFX_H ? GFX_H - 1 : y);
            if (!was) {                      /* where a tap landed: the alignment can be checked in the log */
                ESP_LOGI(TAG, "tap at %d,%d", last_x, last_y);
            }
            scene_touch(last_x, last_y, 1);
            was = 1;
        } else if (was) {
            scene_touch(last_x, last_y, 0);
            was = 0;
        }
    }
    s_nq = 0;
}

void app_main(void)
{
    esp_err_t e = nvs_flash_init();
    if (e == ESP_ERR_NVS_NO_FREE_PAGES || e == ESP_ERR_NVS_NEW_VERSION_FOUND) {
        ESP_ERROR_CHECK(nvs_flash_erase());
        e = nvs_flash_init();
    }
    ESP_ERROR_CHECK(e);

    uint8_t screen = 0;
    if (load("screen", &screen, 1)) {
        s_screen = screen;
    }
    lcd_init(s_screen);
    tp_init();
    gpio_config_t btn = {
        .pin_bit_mask = 1ULL << PIN_BUTTON,
        .mode = GPIO_MODE_INPUT,
        .pull_up_en = GPIO_PULLUP_ENABLE,
    };
    gpio_config(&btn);

    s_px = heap_caps_malloc(GFX_W * STRIP_ROWS * sizeof(uint32_t), MALLOC_CAP_INTERNAL | MALLOC_CAP_8BIT);
    if (!s_px) {
        ESP_LOGE(TAG, "no memory for the strip");
        return;
    }
    if (!load("align", &s_align, sizeof s_align) || !align_sane(&s_align)) {
        align_start();                       /* the first start: the touch is aligned before it is used */
    }
#if !CONFIG_FREERTOS_UNICORE
    s_go = xSemaphoreCreateBinary();
    s_back = xSemaphoreCreateBinary();
    xTaskCreatePinnedToCore(helper, "helper", 8192, NULL, 5, NULL, 1);
    const int cores = 2;
#else
    const int cores = 1;
#endif
    scene_init();
    ESP_LOGI(TAG, "%s on the %s, %dx%d, %d core%s drawing, %u bytes free", scene_name(), BOARD_NAME,
             GFX_W, GFX_H, cores, cores > 1 ? "s" : "", (unsigned)heap_caps_get_free_size(MALLOC_CAP_8BIT));

    uint32_t frames = 0;
    int64_t world_us = 0, strips_us = 0;
    uint32_t stat_at = now_ms();
    for (;;) {
        const uint32_t now = now_ms();
        button(now);
        hand_over();
        const int64_t t0 = esp_timer_get_time();
        scene_frame(now);
        const int64_t t1 = esp_timer_get_time();
        for (int y0 = 0; y0 < GFX_H; y0 += STRIP_ROWS) {
            canvas_t cv = { s_px, y0, y0 + STRIP_ROWS <= GFX_H ? STRIP_ROWS : GFX_H - y0 };
            draw_strip(&cv);
            /* the touch between drawing a strip and sending it: on the 3.5" it shares the screen's bus
             * and waits for the strip before, which lcd_strip would wait for anyway */
            sample();
            lcd_strip(&cv);
        }
        world_us += t1 - t0;
        strips_us += esp_timer_get_time() - t1;
        frames++;
        if (now - stat_at >= 5000) {
            const float secs = (float)(now - stat_at) / 1000.0f;
            ESP_LOGI(TAG, "%.1f frames a second: the world %d ms, the strips %d ms a frame, %u strips late",
                     frames / secs, (int)(world_us / frames / 1000), (int)(strips_us / frames / 1000), lcd_late());
            frames = 0;
            world_us = strips_us = 0;
            stat_at = now;
        }
        vTaskDelay(1);                       /* the idle task's turn: the watchdog checks that it gets one */
    }
}
