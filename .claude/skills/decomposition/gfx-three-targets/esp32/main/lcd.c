/* the screen on esp_lcd's SPI panel IO, with no panel driver component: the start-up commands are
 * in this file, so nothing is downloaded at build. a frame is strips: the first one sends the whole
 * window and RAMWR (0x2C), the rest RAMWRC (0x3C), "go on writing where you stopped"; the ILI9341,
 * the ST7789, the ST7796 and the GC9A01 all know it.
 *
 * start-up values: the ILI9341 v1 from esp_lcd_ili9341 1.2.0, the CYD's v2 and v3 from
 * rzeldent/platformio-espressif32-sunton turned into this landscape, the ST7796 from esp_lcd_st7796
 * 1.3.5, the GC9A01 from ViewOwl.
 * cut from OWLOS Flight Radar's firmware/main/lcd_spi.c (MIT) */
#include <stdlib.h>
#include "lcd.h"
#include "board.h"
#include "driver/ledc.h"
#include "driver/spi_master.h"
#include "esp_attr.h"
#include "esp_heap_caps.h"
#include "esp_lcd_panel_io.h"
#include "esp_log.h"
#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "freertos/task.h"
#if LCD_KIND_GC9A01
#include "i2c_bus.h"
#endif

static const char *TAG = "lcd";

static esp_lcd_panel_io_handle_t s_io;
static uint16_t *s_buf[2];                  /* one is filled while DMA sends the other */
static int s_k;                             /* which one is next */
static int s_profile;
static unsigned s_late;

/* never send a strip while the one before is still going out: in the radar that sometimes hung
 * for ever in the SPI driver's bus lock. the transfer's done callback gives this, the sender takes it */
static SemaphoreHandle_t s_done;

static bool IRAM_ATTR on_strip_done(esp_lcd_panel_io_handle_t io, esp_lcd_panel_io_event_data_t *e, void *ctx)
{
    (void)io;
    (void)e;
    (void)ctx;
    BaseType_t woken = pdFALSE;
    xSemaphoreGiveFromISR(s_done, &woken);
    return woken == pdTRUE;
}

typedef struct {
    uint8_t cmd;
    uint8_t len;
    uint8_t data[15];
    uint8_t wait_ms;
} init_cmd_t;

#if LCD_KIND_CYD
/* the 2.8" CYD is sold in three revisions with the same pins and three different screens:
 *   v1  micro USB   ILI9341, BGR, no inversion
 *   v2  USB-C       ILI9341 with its own power and gamma values, inversion on
 *   v3  "7789"      ST7789, RGB and mirrored on one axis against v1, inversion on
 * nobody can tell from outside, so all three are here and BOOT goes from one to the next.
 * each starts with a software reset, so one can follow another */
static const init_cmd_t INIT_V1[] = {
    { 0x01, 0, { 0 }, 120 },                                  /* software reset */
    { 0x11, 0, { 0 }, 120 },                                  /* sleep out */
    { 0xCF, 3, { 0x00, 0xAA, 0xE0 }, 0 },                    /* power control B */
    { 0xED, 4, { 0x67, 0x03, 0x12, 0x81 }, 0 },              /* power on sequence */
    { 0xE8, 3, { 0x8A, 0x01, 0x78 }, 0 },                    /* driver timing A */
    { 0xCB, 5, { 0x39, 0x2C, 0x00, 0x34, 0x02 }, 0 },        /* power control A */
    { 0xF7, 1, { 0x20 }, 0 },                                /* pump ratio */
    { 0xEA, 2, { 0x00, 0x00 }, 0 },                          /* driver timing B */
    { 0xC0, 1, { 0x23 }, 0 },                                /* power control 1 */
    { 0xC1, 1, { 0x11 }, 0 },                                /* power control 2 */
    { 0xC5, 2, { 0x43, 0x4C }, 0 },                          /* VCOM 1 */
    { 0xC7, 1, { 0xA0 }, 0 },                                /* VCOM 2 */
    { 0xB1, 2, { 0x00, 0x1B }, 0 },                          /* frame rate 70 Hz */
    { 0xF2, 1, { 0x00 }, 0 },                                /* 3-gamma off */
    { 0x26, 1, { 0x01 }, 0 },                                /* gamma curve 1 */
    { 0xE0, 15, { 0x1F, 0x36, 0x36, 0x3A, 0x0C, 0x05, 0x4F, 0x87, 0x3C, 0x08, 0x11, 0x35, 0x19, 0x13, 0x00 }, 0 },
    { 0xE1, 15, { 0x00, 0x09, 0x09, 0x05, 0x13, 0x0A, 0x30, 0x78, 0x43, 0x07, 0x0E, 0x0A, 0x26, 0x2C, 0x1F }, 0 },
    { 0xB7, 1, { 0x07 }, 0 },                                /* entry mode */
    { 0xB6, 3, { 0x08, 0x82, 0x27 }, 0 },                    /* display function */
    { 0x36, 1, { LCD_MADCTL }, 0 },                          /* landscape, BGR */
    { 0x3A, 1, { 0x55 }, 0 },                                /* 16 bits a pixel */
    { 0x20, 0, { 0 }, 0 },                                   /* no inversion */
    { 0x29, 0, { 0 }, 20 },                                  /* display on */
};
static const init_cmd_t INIT_V2[] = {
    { 0x01, 0, { 0 }, 120 },
    { 0xCF, 3, { 0x00, 0xC1, 0x30 }, 0 },
    { 0xED, 4, { 0x64, 0x03, 0x12, 0x81 }, 0 },
    { 0xE8, 3, { 0x85, 0x00, 0x78 }, 0 },
    { 0xCB, 5, { 0x39, 0x2C, 0x00, 0x34, 0x02 }, 0 },
    { 0xF7, 1, { 0x20 }, 0 },
    { 0xEA, 2, { 0x00, 0x00 }, 0 },
    { 0xC0, 1, { 0x10 }, 0 },
    { 0xC1, 1, { 0x00 }, 0 },
    { 0xC5, 2, { 0x30, 0x30 }, 0 },
    { 0xC7, 1, { 0xB7 }, 0 },
    { 0x3A, 1, { 0x55 }, 0 },
    { 0x36, 1, { LCD_MADCTL }, 0 },                          /* the same way round as v1 */
    { 0xB1, 2, { 0x00, 0x1A }, 0 },
    { 0xB6, 3, { 0x08, 0x82, 0x27 }, 0 },
    { 0xF2, 1, { 0x00 }, 0 },
    { 0x26, 1, { 0x01 }, 0 },
    { 0xE0, 15, { 0x0F, 0x2A, 0x28, 0x08, 0x0E, 0x08, 0x54, 0xA9, 0x43, 0x0A, 0x0F, 0x00, 0x00, 0x00, 0x00 }, 0 },
    { 0xE1, 15, { 0x00, 0x15, 0x17, 0x07, 0x11, 0x06, 0x2B, 0x56, 0x3C, 0x05, 0x10, 0x0F, 0x3F, 0x3F, 0x0F }, 0 },
    { 0x21, 0, { 0 }, 0 },                                   /* inversion on: this panel needs it */
    { 0x11, 0, { 0 }, 120 },
    { 0x29, 0, { 0 }, 20 },
};
/* against v1 it is RGB, not BGR, and mirrored on one axis: MADCTL loses BGR and MX, 0xE8 -> 0xA0.
 * with v1's start-up a v3 shows light blue on white and stands on its head, which is those three */
static const init_cmd_t INIT_V3[] = {
    { 0x01, 0, { 0 }, 150 },                                 /* software reset */
    { 0x11, 0, { 0 }, 120 },                                 /* sleep out */
    { 0x3A, 1, { 0x55 }, 10 },                               /* 16 bits a pixel */
    { 0x36, 1, { 0xA0 }, 0 },                                /* MY|MV, RGB */
    { 0x21, 0, { 0 }, 0 },                                   /* inversion on */
    { 0x13, 0, { 0 }, 10 },                                  /* normal display mode */
    { 0x29, 0, { 0 }, 20 },
};
#endif

#if LCD_KIND_ST7796
static const init_cmd_t INIT_ST7796[] = {
    { 0x01, 0, { 0 }, 120 },                                 /* software reset (no reset pin) */
    { 0x11, 0, { 0 }, 100 },                                 /* sleep out */
    { 0x36, 1, { LCD_MADCTL }, 0 },
    { 0x3A, 1, { 0x55 }, 0 },                                /* 16 bits a pixel */
    { 0xF0, 1, { 0xC3 }, 0 },                                /* command set unlock, part 1 */
    { 0xF0, 1, { 0x96 }, 0 },                                /* and part 2 */
    { 0xB4, 1, { 0x01 }, 0 },
    { 0xB7, 1, { 0xC6 }, 0 },
    { 0xE8, 8, { 0x40, 0x8A, 0x00, 0x00, 0x29, 0x19, 0xA5, 0x33 }, 0 },
    { 0xC1, 1, { 0x06 }, 0 },
    { 0xC2, 1, { 0xA7 }, 0 },
    { 0xC5, 1, { 0x18 }, 0 },
    { 0xE0, 14, { 0xF0, 0x09, 0x0B, 0x06, 0x04, 0x15, 0x2F, 0x54, 0x42, 0x3C, 0x17, 0x14, 0x18, 0x1B }, 0 },
    { 0xE1, 14, { 0xF0, 0x09, 0x0B, 0x06, 0x04, 0x03, 0x2D, 0x43, 0x42, 0x3B, 0x16, 0x14, 0x17, 0x1B }, 0 },
    { 0xF0, 1, { 0x3C }, 0 },                                /* lock again */
    { 0xF0, 1, { 0x69 }, 0 },
    { 0x20, 0, { 0 }, 0 },                                   /* no inversion */
    { 0x29, 0, { 0 }, 20 },                                  /* display on */
};
#endif

#if LCD_KIND_GC9A01
static const init_cmd_t INIT_GC9A01[] = {
    { 0xEF, 0, { 0 }, 0 },
    { 0xEB, 1, { 0x14 }, 0 },
    { 0xFE, 0, { 0 }, 0 },
    { 0xEF, 0, { 0 }, 0 },
    { 0xEB, 1, { 0x14 }, 0 },
    { 0x84, 1, { 0x40 }, 0 },
    { 0x85, 1, { 0xFF }, 0 },
    { 0x86, 1, { 0xFF }, 0 },
    { 0x87, 1, { 0xFF }, 0 },
    { 0x88, 1, { 0x0A }, 0 },
    { 0x89, 1, { 0x21 }, 0 },
    { 0x8A, 1, { 0x00 }, 0 },
    { 0x8B, 1, { 0x80 }, 0 },
    { 0x8C, 1, { 0x01 }, 0 },
    { 0x8D, 1, { 0x01 }, 0 },
    { 0x8E, 1, { 0xFF }, 0 },
    { 0x8F, 1, { 0xFF }, 0 },
    { 0xB6, 2, { 0x00, 0x20 }, 0 },
    { 0x36, 1, { LCD_MADCTL }, 0 },
    { 0x3A, 1, { 0x05 }, 0 },                                /* 16 bits a pixel */
    { 0x90, 4, { 0x08, 0x08, 0x08, 0x08 }, 0 },
    { 0xBD, 1, { 0x06 }, 0 },
    { 0xBC, 1, { 0x00 }, 0 },
    { 0xFF, 3, { 0x60, 0x01, 0x04 }, 0 },
    { 0xC3, 1, { 0x13 }, 0 },
    { 0xC4, 1, { 0x13 }, 0 },
    { 0xC9, 1, { 0x22 }, 0 },
    { 0xBE, 1, { 0x11 }, 0 },
    { 0xE1, 2, { 0x10, 0x0E }, 0 },
    { 0xDF, 3, { 0x21, 0x0C, 0x02 }, 0 },
    { 0xF0, 6, { 0x45, 0x09, 0x08, 0x08, 0x26, 0x2A }, 0 },
    { 0xF1, 6, { 0x43, 0x70, 0x72, 0x36, 0x37, 0x6F }, 0 },
    { 0xF2, 6, { 0x45, 0x09, 0x08, 0x08, 0x26, 0x2A }, 0 },
    { 0xF3, 6, { 0x43, 0x70, 0x72, 0x36, 0x37, 0x6F }, 0 },
    { 0xED, 2, { 0x1B, 0x0B }, 0 },
    { 0xAE, 1, { 0x77 }, 0 },
    { 0xCD, 1, { 0x63 }, 0 },
    { 0x70, 9, { 0x07, 0x07, 0x04, 0x0E, 0x0F, 0x09, 0x07, 0x08, 0x03 }, 0 },
    { 0xE8, 1, { 0x34 }, 0 },
    { 0x62, 12, { 0x18, 0x0D, 0x71, 0xED, 0x70, 0x70, 0x18, 0x0F, 0x71, 0xEF, 0x70, 0x70 }, 0 },
    { 0x63, 12, { 0x18, 0x11, 0x71, 0xF1, 0x70, 0x70, 0x18, 0x13, 0x71, 0xF3, 0x70, 0x70 }, 0 },
    { 0x64, 7, { 0x28, 0x29, 0xF1, 0x01, 0xF1, 0x00, 0x07 }, 0 },
    { 0x66, 10, { 0x3C, 0x00, 0xCD, 0x67, 0x45, 0x45, 0x10, 0x00, 0x00, 0x00 }, 0 },
    { 0x67, 10, { 0x00, 0x3C, 0x00, 0x00, 0x00, 0x01, 0x54, 0x10, 0x32, 0x98 }, 0 },
    { 0x74, 7, { 0x10, 0x85, 0x80, 0x00, 0x00, 0x4E, 0x00 }, 0 },
    { 0x98, 2, { 0x3E, 0x07 }, 0 },
    { 0x35, 0, { 0 }, 0 },                                   /* tearing line on (the pin is not used) */
    { 0x21, 0, { 0 }, 0 },                                   /* inversion on: this panel needs it */
    { 0x11, 0, { 0 }, 120 },
    { 0x29, 0, { 0 }, 20 },
};

/* the PI4IOE5V6408 expander holds the screen's and the touch's resets and the backlight: all three
 * outputs, the resets low a moment, then let go */
static void expander_power_on(void)
{
    i2c_master_dev_handle_t ex = i2c_dev(IOEX_ADDR);
    const uint8_t mask = IOEX_BIT_BL | IOEX_BIT_RST | IOEX_BIT_TRST;
    const uint8_t seq[][2] = {
        { 0x03, mask },                      /* direction: these are outputs */
        { 0x07, (uint8_t)~mask },            /* not high-impedance */
        { 0x0B, 0x00 },                      /* no pulls */
        { 0x05, IOEX_BIT_BL },               /* the resets low, the backlight on */
    };
    for (size_t i = 0; i < sizeof seq / sizeof seq[0]; i++) {
        if (i2c_master_transmit(ex, seq[i], 2, 100) != ESP_OK) {
            ESP_LOGE(TAG, "expander register %02x not written", seq[i][0]);
        }
    }
    vTaskDelay(pdMS_TO_TICKS(20));
    const uint8_t go[2] = { 0x05, mask };    /* the resets let go */
    i2c_master_transmit(ex, go, 2, 100);
    vTaskDelay(pdMS_TO_TICKS(120));
}
#endif

typedef struct {
    const char *name;
    const init_cmd_t *cmds;
    int n;
} profile_t;
#define PROFILE(name, t) { name, t, (int)(sizeof t / sizeof t[0]) }

static const profile_t PROFILES[] = {
#if LCD_KIND_CYD
    PROFILE("ILI9341 V2", INIT_V2),          /* most of those sold: the first one tried */
    PROFILE("ILI9341 V1", INIT_V1),
    PROFILE("ST7789 V3", INIT_V3),
#elif LCD_KIND_ST7796
    PROFILE("ST7796", INIT_ST7796),
#else
    PROFILE("GC9A01", INIT_GC9A01),
#endif
};
#define NPROFILES ((int)(sizeof PROFILES / sizeof PROFILES[0]))

static void cmd(uint8_t c, const uint8_t *d, size_t n)
{
    ESP_ERROR_CHECK(esp_lcd_panel_io_tx_param(s_io, c, d, n));
}

static void run_profile(void)
{
    const profile_t *p = &PROFILES[s_profile];
    for (int i = 0; i < p->n; i++) {
        cmd(p->cmds[i].cmd, p->cmds[i].len ? p->cmds[i].data : NULL, p->cmds[i].len);
        if (p->cmds[i].wait_ms) {
            vTaskDelay(pdMS_TO_TICKS(p->cmds[i].wait_ms));
        }
    }
}

int lcd_profiles(void)
{
    return NPROFILES;
}

const char *lcd_profile_name(void)
{
    return PROFILES[s_profile].name;
}

void lcd_profile(int p)
{
    s_profile = (p >= 0 && p < NPROFILES) ? p : 0;
    if (xSemaphoreTake(s_done, pdMS_TO_TICKS(200)) != pdTRUE) {   /* the last strip out first */
        s_late++;
    }
    run_profile();
    xSemaphoreGive(s_done);
    ESP_LOGI(TAG, "screen started as %s", PROFILES[s_profile].name);
}

void lcd_init(int profile)
{
    s_profile = (profile >= 0 && profile < NPROFILES) ? profile : 0;
    if (PIN_LCD_BL >= 0) {
        ledc_timer_config_t t = {
            .speed_mode = LEDC_LOW_SPEED_MODE,
            .duty_resolution = LEDC_TIMER_10_BIT,
            .timer_num = LEDC_TIMER_0,
            .freq_hz = 5000,
            .clk_cfg = LEDC_AUTO_CLK,
        };
        ESP_ERROR_CHECK(ledc_timer_config(&t));
        ledc_channel_config_t c = {
            .gpio_num = PIN_LCD_BL,
            .speed_mode = LEDC_LOW_SPEED_MODE,
            .channel = LEDC_CHANNEL_0,
            .timer_sel = LEDC_TIMER_0,
            .duty = 0,                           /* dark until the screen has been started */
        };
        ESP_ERROR_CHECK(ledc_channel_config(&c));
    }
#if LCD_KIND_GC9A01
    expander_power_on();
#endif

    const size_t strip_bytes = GFX_W * STRIP_ROWS * sizeof(uint16_t);
    spi_bus_config_t bus = {
        .sclk_io_num = PIN_LCD_SCLK,
        .mosi_io_num = PIN_LCD_MOSI,
        .miso_io_num = PIN_LCD_MISO,
        .quadwp_io_num = -1,
        .quadhd_io_num = -1,
        .max_transfer_sz = (int)strip_bytes + 8,
    };
    ESP_ERROR_CHECK(spi_bus_initialize(SPI2_HOST, &bus, SPI_DMA_CH_AUTO));

    esp_lcd_panel_io_spi_config_t io = {
        .dc_gpio_num = PIN_LCD_DC,
        .cs_gpio_num = PIN_LCD_CS,
        .pclk_hz = LCD_SPI_HZ,
        .lcd_cmd_bits = 8,
        .lcd_param_bits = 8,
        .spi_mode = 0,
        .trans_queue_depth = 4,
        .on_color_trans_done = on_strip_done,
    };
    s_done = xSemaphoreCreateBinary();
    xSemaphoreGive(s_done);                      /* nothing is going out yet */
    ESP_ERROR_CHECK(esp_lcd_new_panel_io_spi((esp_lcd_spi_bus_handle_t)SPI2_HOST, &io, &s_io));

    /* DMA reads only internal RAM marked for it */
    for (int k = 0; k < 2; k++) {
        s_buf[k] = heap_caps_malloc(strip_bytes, MALLOC_CAP_DMA | MALLOC_CAP_INTERNAL);
        if (!s_buf[k]) {
            ESP_LOGE(TAG, "no DMA memory for the strips");
            abort();
        }
    }
    run_profile();
    if (PIN_LCD_BL >= 0) {
        ledc_set_duty(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_0, 1023);
        ledc_update_duty(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_0);
    }
    ESP_LOGI(TAG, "%s %dx%d, SPI %d MHz, %d-row strips", PROFILES[s_profile].name, GFX_W, GFX_H,
             LCD_SPI_HZ / 1000000, STRIP_ROWS);
}

void lcd_strip(const canvas_t *cv)
{
    uint16_t *buf = s_buf[s_k];
    s_k ^= 1;
    /* this buffer went out two strips ago, and the strip after it waited for that: it is free */
    gfx_pack565(cv, buf, 1);
    if (xSemaphoreTake(s_done, pdMS_TO_TICKS(200)) != pdTRUE) {   /* the strip before has gone */
        s_late++;
    }
    const size_t bytes = GFX_W * (size_t)cv->h * sizeof(uint16_t);
    if (cv->y0 == 0) {
        const uint8_t cols[4] = { 0, 0, (GFX_W - 1) >> 8, (GFX_W - 1) & 255 };
        const uint8_t rows[4] = { 0, 0, (GFX_H - 1) >> 8, (GFX_H - 1) & 255 };
        cmd(0x2A, cols, 4);
        cmd(0x2B, rows, 4);
        ESP_ERROR_CHECK(esp_lcd_panel_io_tx_color(s_io, 0x2C, buf, bytes));
    } else {
        ESP_ERROR_CHECK(esp_lcd_panel_io_tx_color(s_io, 0x3C, buf, bytes));
    }
}

unsigned lcd_late(void)
{
    return s_late;
}

void lcd_wait_idle(void)
{
    if (xSemaphoreTake(s_done, pdMS_TO_TICKS(200)) != pdTRUE) {
        s_late++;
    }
    xSemaphoreGive(s_done);
}
