// The wiring's displays (docs/ARCHITECTURE.md 8): the server draws each picture and sends it as a frame; a
// display shows it as its pixels come, a strip at a time - no picture is ever held whole, so a classic ESP32
// with no PSRAM shows 480 x 320. SPI panels (ILI9341, ILI9486, ST7789, ST7796, GC9A01) and the SSD1306 OLED on
// I2C. The start-up tables and MADCTL values are the skills' esp32-lcd-touch (panels/*.md): the ILI9341, the
// ILI9486, the ST7796 and the GC9A01 measured on boards there, the ST7789 built; the rotations past those boards'
// own are reasoned, and a picture that comes mirrored is a rotation option to try.
#include <stdlib.h>
#include <string.h>

#include "board.h"
#include "driver/gpio.h"
#include "driver/spi_master.h"
#include "esp_heap_caps.h"
#include "esp_log.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "gfx.h"
#include "i2c_bus.h"

static const char *TAG = "screens";

#define STRIP_PIXELS 7680                    // 15 KB of DMA memory: 24 rows of 320, 16 of 480

typedef enum { P_NONE, P_ILI9341, P_ILI9486, P_ST7789, P_ST7796, P_GC9A01, P_SSD1306 } panel_t;

typedef struct {
    uint8_t cmd;
    uint8_t len;
    uint8_t data[15];
    uint8_t wait_ms;
} init_cmd_t;

typedef struct {
    panel_t panel;
    bool on;
    int device;
    int w;                                   // the picture as the server draws it, after the rotation
    int h;
    int xoff;                                // where it starts in the controller's own memory
    int yoff;
    int cs;
    int dc;
    int bl;
    int pwm;                                 // the backlight's PWM channel; -1: none
    int brightness;
    bool shown;                              // a picture came: the backlight may come on
    spi_device_handle_t spi;
    int row;                                 // the frame as it comes: the next row a strip starts at
    int fill;                                // pixels in the strip
    i2c_bus *bus;                            // SSD1306
    uint8_t addr;
    uint8_t *pages;
    uint32_t at;
} screen_t;

static screen_t s_screen[OWL_MAX_DISPLAYS];
static int s_count;
static uint16_t *s_strip;                    // the pixels of one strip, high byte first: one frame at a time
static bool s_bus_up;
static spi_host_device_t s_host;
static int s_bus_sclk = -1;
static int s_bus_mosi = -1;
static owl_node *s_node;

/* -- the panels' start-up (the skills' esp32-lcd-touch, a file a panel) ------------------------------------- */

static const init_cmd_t ILI9341[] = {        // Espressif's esp_lcd_ili9341, measured on the CYD v1
    { 0x11, 0, { 0 }, 120 },
    { 0xCF, 3, { 0x00, 0xAA, 0xE0 }, 0 },
    { 0xED, 4, { 0x67, 0x03, 0x12, 0x81 }, 0 },
    { 0xE8, 3, { 0x8A, 0x01, 0x78 }, 0 },
    { 0xCB, 5, { 0x39, 0x2C, 0x00, 0x34, 0x02 }, 0 },
    { 0xF7, 1, { 0x20 }, 0 },
    { 0xEA, 2, { 0x00, 0x00 }, 0 },
    { 0xC0, 1, { 0x23 }, 0 },
    { 0xC1, 1, { 0x11 }, 0 },
    { 0xC5, 2, { 0x43, 0x4C }, 0 },
    { 0xC7, 1, { 0xA0 }, 0 },
    { 0xB1, 2, { 0x00, 0x1B }, 0 },
    { 0xF2, 1, { 0x00 }, 0 },
    { 0x26, 1, { 0x01 }, 0 },
    { 0xE0, 15, { 0x1F, 0x36, 0x36, 0x3A, 0x0C, 0x05, 0x4F, 0x87, 0x3C, 0x08, 0x11, 0x35, 0x19, 0x13, 0x00 }, 0 },
    { 0xE1, 15, { 0x00, 0x09, 0x09, 0x05, 0x13, 0x0A, 0x30, 0x78, 0x43, 0x07, 0x0E, 0x0A, 0x26, 0x2C, 0x1F }, 0 },
    { 0xB7, 1, { 0x07 }, 0 },
    { 0xB6, 3, { 0x08, 0x82, 0x27 }, 0 },
    { 0x3A, 1, { 0x55 }, 0 },
};

static const init_cmd_t ILI9486[] = {        // the Waveshare 3.5" RPi LCD (A), measured on the Air Quality board
    { 0x11, 0, { 0 }, 120 },
    { 0x3A, 1, { 0x55 }, 0 },
    { 0xC2, 1, { 0x44 }, 0 },
    { 0xC5, 4, { 0x00, 0x00, 0x00, 0x00 }, 0 },
    { 0xE0, 15, { 0x0F, 0x1F, 0x1C, 0x0C, 0x0F, 0x08, 0x48, 0x98, 0x37, 0x0A, 0x13, 0x04, 0x11, 0x0D, 0x00 }, 0 },
    { 0xE1, 15, { 0x0F, 0x32, 0x2E, 0x0B, 0x0D, 0x05, 0x47, 0x75, 0x37, 0x06, 0x10, 0x03, 0x24, 0x20, 0x00 }, 0 },
};

static const init_cmd_t ST7796[] = {         // Espressif's esp_lcd_st7796 1.3.5, measured on the 3.5" E32R35T
    { 0x11, 0, { 0 }, 120 },
    { 0x3A, 1, { 0x55 }, 0 },
    { 0xF0, 1, { 0xC3 }, 0 },                // the extended command set unlocked, in two parts
    { 0xF0, 1, { 0x96 }, 0 },
    { 0xB4, 1, { 0x01 }, 0 },
    { 0xB7, 1, { 0xC6 }, 0 },
    { 0xE8, 8, { 0x40, 0x8A, 0x00, 0x00, 0x29, 0x19, 0xA5, 0x33 }, 0 },
    { 0xC1, 1, { 0x06 }, 0 },
    { 0xC2, 1, { 0xA7 }, 0 },
    { 0xC5, 1, { 0x18 }, 0 },
    { 0xE0, 14, { 0xF0, 0x09, 0x0B, 0x06, 0x04, 0x15, 0x2F, 0x54, 0x42, 0x3C, 0x17, 0x14, 0x18, 0x1B }, 0 },
    { 0xE1, 14, { 0xF0, 0x09, 0x0B, 0x06, 0x04, 0x03, 0x2D, 0x43, 0x42, 0x3B, 0x16, 0x14, 0x17, 0x1B }, 0 },
    { 0xF0, 1, { 0x3C }, 0 },                // and locked again
    { 0xF0, 1, { 0x69 }, 0 },
};

static const init_cmd_t ST7789[] = {         // the chip's own settings, as Espressif's esp_lcd starts it
    { 0x11, 0, { 0 }, 120 },
    { 0x3A, 1, { 0x55 }, 10 },
    { 0x13, 0, { 0 }, 10 },
};

static const init_cmd_t GC9A01[] = {         // ViewOwl's lcd_gc9a01.c, measured on the CrowPanel 1.28"
    { 0xEF, 0, { 0 }, 0 }, { 0xEB, 1, { 0x14 }, 0 }, { 0xFE, 0, { 0 }, 0 }, { 0xEF, 0, { 0 }, 0 },
    { 0xEB, 1, { 0x14 }, 0 }, { 0x84, 1, { 0x40 }, 0 }, { 0x85, 1, { 0xFF }, 0 }, { 0x86, 1, { 0xFF }, 0 },
    { 0x87, 1, { 0xFF }, 0 }, { 0x88, 1, { 0x0A }, 0 }, { 0x89, 1, { 0x21 }, 0 }, { 0x8A, 1, { 0x00 }, 0 },
    { 0x8B, 1, { 0x80 }, 0 }, { 0x8C, 1, { 0x01 }, 0 }, { 0x8D, 1, { 0x01 }, 0 }, { 0x8E, 1, { 0xFF }, 0 },
    { 0x8F, 1, { 0xFF }, 0 }, { 0xB6, 2, { 0x00, 0x20 }, 0 }, { 0x3A, 1, { 0x05 }, 0 },
    { 0x90, 4, { 0x08, 0x08, 0x08, 0x08 }, 0 }, { 0xBD, 1, { 0x06 }, 0 }, { 0xBC, 1, { 0x00 }, 0 },
    { 0xFF, 3, { 0x60, 0x01, 0x04 }, 0 }, { 0xC3, 1, { 0x13 }, 0 }, { 0xC4, 1, { 0x13 }, 0 }, { 0xC9, 1, { 0x22 }, 0 },
    { 0xBE, 1, { 0x11 }, 0 }, { 0xE1, 2, { 0x10, 0x0E }, 0 }, { 0xDF, 3, { 0x21, 0x0C, 0x02 }, 0 },
    { 0xF0, 6, { 0x45, 0x09, 0x08, 0x08, 0x26, 0x2A }, 0 }, { 0xF1, 6, { 0x43, 0x70, 0x72, 0x36, 0x37, 0x6F }, 0 },
    { 0xF2, 6, { 0x45, 0x09, 0x08, 0x08, 0x26, 0x2A }, 0 }, { 0xF3, 6, { 0x43, 0x70, 0x72, 0x36, 0x37, 0x6F }, 0 },
    { 0xED, 2, { 0x1B, 0x0B }, 0 }, { 0xAE, 1, { 0x77 }, 0 }, { 0xCD, 1, { 0x63 }, 0 },
    { 0x70, 9, { 0x07, 0x07, 0x04, 0x0E, 0x0F, 0x09, 0x07, 0x08, 0x03 }, 0 }, { 0xE8, 1, { 0x34 }, 0 },
    { 0x62, 12, { 0x18, 0x0D, 0x71, 0xED, 0x70, 0x70, 0x18, 0x0F, 0x71, 0xEF, 0x70, 0x70 }, 0 },
    { 0x63, 12, { 0x18, 0x11, 0x71, 0xF1, 0x70, 0x70, 0x18, 0x13, 0x71, 0xF3, 0x70, 0x70 }, 0 },
    { 0x64, 7, { 0x28, 0x29, 0xF1, 0x01, 0xF1, 0x00, 0x07 }, 0 },
    { 0x66, 10, { 0x3C, 0x00, 0xCD, 0x67, 0x45, 0x45, 0x10, 0x00, 0x00, 0x00 }, 0 },
    { 0x67, 10, { 0x00, 0x3C, 0x00, 0x00, 0x00, 0x01, 0x54, 0x10, 0x32, 0x98 }, 0 },
    { 0x74, 7, { 0x10, 0x85, 0x80, 0x00, 0x00, 0x4E, 0x00 }, 0 }, { 0x98, 2, { 0x3E, 0x07 }, 0 },
    { 0x35, 0, { 0 }, 0 },
    { 0x11, 0, { 0 }, 120 },
};

/* MADCTL by rotation (MY 0x80, MX 0x40, MV 0x20, BGR 0x08): the ILI9341's family has MX and MY alike in
   its landscapes, the ST7789's has them apart; the ST7796's are the ILI's half a turn on, so that its
   rotation 1 is the E32R35T's measured 0xE8 with BGR; the GC9A01's rotation 0 is the CrowPanel's measured 0x68 */
static const uint8_t MADCTL_ILI[4] = { 0x40, 0x20, 0x80, 0xE0 };
static const uint8_t MADCTL_ST[4] = { 0x00, 0x60, 0xC0, 0xA0 };
static const uint8_t MADCTL_ST7796[4] = { 0x80, 0xE0, 0x40, 0x20 };
static const uint8_t MADCTL_GC[4] = { 0x68, 0xC8, 0xA8, 0x08 };

/* -- the SPI bus -------------------------------------------------------------------------------------------- */

/* every byte of the ILI9486 board goes as a 16-bit word of its own: its shift registers make it 16 bits wide */
static void tx16(screen_t *s, uint8_t b)
{
    spi_transaction_t t = { .length = 16, .flags = SPI_TRANS_USE_TXDATA };
    t.tx_data[0] = 0x00;
    t.tx_data[1] = b;
    gpio_set_level(s->cs, 0);
    spi_device_polling_transmit(s->spi, &t);
    gpio_set_level(s->cs, 1);
}

static void cmd(screen_t *s, uint8_t c, const uint8_t *d, int n)
{
    if (s->panel == P_ILI9486) {
        gpio_set_level(s->dc, 0);
        tx16(s, c);
        gpio_set_level(s->dc, 1);
        for (int i = 0; i < n; i++) {
            tx16(s, d[i]);
        }
        return;
    }
    spi_transaction_t t = { .length = 8, .flags = SPI_TRANS_USE_TXDATA };
    t.tx_data[0] = c;
    gpio_set_level(s->dc, 0);
    spi_device_polling_transmit(s->spi, &t);
    if (n > 0) {
        spi_transaction_t p = { .length = (size_t)n * 8, .tx_buffer = d };
        gpio_set_level(s->dc, 1);
        spi_device_polling_transmit(s->spi, &p);
    }
}

static void run_table(screen_t *s, const init_cmd_t *table, size_t count)
{
    for (size_t i = 0; i < count; i++) {
        cmd(s, table[i].cmd, table[i].len ? table[i].data : NULL, table[i].len);
        if (table[i].wait_ms) {
            vTaskDelay(pdMS_TO_TICKS(table[i].wait_ms));
        }
    }
}

static void window(screen_t *s, int x0, int y0, int x1, int y1)       // inclusive
{
    x0 += s->xoff;
    x1 += s->xoff;
    y0 += s->yoff;
    y1 += s->yoff;
    const uint8_t ca[4] = { (uint8_t)(x0 >> 8), (uint8_t)x0, (uint8_t)(x1 >> 8), (uint8_t)x1 };
    const uint8_t ra[4] = { (uint8_t)(y0 >> 8), (uint8_t)y0, (uint8_t)(y1 >> 8), (uint8_t)y1 };
    cmd(s, 0x2A, ca, 4);
    cmd(s, 0x2B, ra, 4);
    cmd(s, 0x2C, NULL, 0);                   // memory write: the pixels follow
}

/* the strip's pixels, rows `rows` from s->row on */
static void send_strip(screen_t *s, int pixels)
{
    if (pixels <= 0) {
        return;
    }
    int rows = (pixels + s->w - 1) / s->w;
    window(s, 0, s->row, s->w - 1, s->row + rows - 1);
    spi_transaction_t t = { .length = (size_t)pixels * 16, .tx_buffer = s_strip };
    gpio_set_level(s->dc, 1);
    if (s->panel == P_ILI9486) {
        gpio_set_level(s->cs, 0);            // the whole strip in one CS low
        spi_device_transmit(s->spi, &t);
        gpio_set_level(s->cs, 1);
    } else {
        spi_device_transmit(s->spi, &t);
    }
    s->row += rows;
}

static bool bus_for(int sclk, int mosi)
{
    if (s_bus_up) {
        return sclk == s_bus_sclk && mosi == s_bus_mosi;   // one SPI bus for all the panels
    }
#if CONFIG_IDF_TARGET_ESP32
    s_host = (sclk == 18 && mosi == 23) ? SPI3_HOST : SPI2_HOST;   // the classic chip's VSPI pins, else HSPI's
#else
    s_host = SPI2_HOST;
#endif
    spi_bus_config_t bus = {
        .sclk_io_num = sclk,
        .mosi_io_num = mosi,
        .miso_io_num = -1,                   // nothing is ever read back
        .quadwp_io_num = -1,
        .quadhd_io_num = -1,
        .max_transfer_sz = STRIP_PIXELS * 2 + 8,
    };
    if (spi_bus_initialize(s_host, &bus, SPI_DMA_CH_AUTO) != ESP_OK) {
        return false;
    }
    s_bus_up = true;
    s_bus_sclk = sclk;
    s_bus_mosi = mosi;
    return true;
}

static void backlight(screen_t *s)
{
    if (s->pwm >= 0) {
        uint32_t level = s->shown ? (uint32_t)s->brightness : 0;   // dark till the first picture: no start-up noise seen
        pwm_duty(s->pwm, 1024 * level / 100);
    }
}

/* the display black, before any picture */
static void clear(screen_t *s)
{
    memset(s_strip, 0, STRIP_PIXELS * 2);
    int rows = STRIP_PIXELS / s->w;
    s->row = 0;
    while (s->row < s->h) {
        int n = (s->h - s->row < rows ? s->h - s->row : rows) * s->w;
        send_strip(s, n);
    }
}

static bool start_spi(owl_node *n, screen_t *s, const owl_device *dev, int rotation)
{
    int sclk = owl_device_pin(dev, "sclk");
    int mosi = owl_device_pin(dev, "mosi");
    s->cs = owl_device_pin(dev, "cs");
    s->dc = owl_device_pin(dev, "dc");
    int rst = owl_device_pin(dev, "rst");
    s->bl = owl_device_pin(dev, "bl");
    if (!GPIO_IS_VALID_OUTPUT_GPIO(s->dc) || (s->cs >= 0 && !GPIO_IS_VALID_OUTPUT_GPIO(s->cs)) ||
        (s->panel == P_ILI9486 && s->cs < 0) || !bus_for(sclk, mosi)) {
        return false;
    }
    if (s_strip == NULL) {
        s_strip = heap_caps_malloc(STRIP_PIXELS * 2, MALLOC_CAP_DMA | MALLOC_CAP_INTERNAL);
        if (s_strip == NULL) {
            ESP_LOGE(TAG, "no room for a strip of %d pixels", STRIP_PIXELS);
            return false;
        }
    }
    int mhz = (int)owl_node_option(n, s->device, "mhz", 40);
    spi_device_interface_config_t dc = {
        .mode = 0,
        .clock_speed_hz = mhz * 1000 * 1000,
        .spics_io_num = s->panel == P_ILI9486 ? -1 : s->cs,   // the ILI9486's CS by hand: a pulse per word
        .queue_size = 1,
        .flags = SPI_DEVICE_HALFDUPLEX,      // it only ever writes
    };
    if (spi_bus_add_device(s_host, &dc, &s->spi) != ESP_OK) {
        return false;
    }
    gpio_reset_pin(s->dc);
    gpio_set_direction(s->dc, GPIO_MODE_OUTPUT);
    if (s->panel == P_ILI9486) {
        gpio_reset_pin(s->cs);
        gpio_set_direction(s->cs, GPIO_MODE_OUTPUT);
        gpio_set_level(s->cs, 1);
    }
    if (s->bl >= 0) {
        s->pwm = pwm_take(s->bl, 5000, 10, false);
        backlight(s);
    }
    if (rst >= 0 && GPIO_IS_VALID_OUTPUT_GPIO(rst)) {
        gpio_reset_pin(rst);
        gpio_set_direction(rst, GPIO_MODE_OUTPUT);
        gpio_set_level(rst, 0);              // low 10 ms, high, 120 ms (the ILI9486's datasheet; enough for all)
        vTaskDelay(pdMS_TO_TICKS(10));
        gpio_set_level(rst, 1);
        vTaskDelay(pdMS_TO_TICKS(120));
    } else {
        cmd(s, 0x01, NULL, 0);               // a software reset: most boards tie the panel's own reset high
        vTaskDelay(pdMS_TO_TICKS(150));
    }

    rotation &= 3;
    bool bgr = owl_node_option(n, s->device, "bgr", 1) == 1;
    bool invert = owl_node_option(n, s->device, "invert", s->panel == P_ST7789 ? 1 : 0) == 1;
    uint8_t madctl;
    switch (s->panel) {
    case P_ILI9341:
        run_table(s, ILI9341, sizeof ILI9341 / sizeof ILI9341[0]);
        madctl = (uint8_t)(MADCTL_ILI[rotation] | (bgr ? 0x08 : 0));
        break;
    case P_ILI9486:
        run_table(s, ILI9486, sizeof ILI9486 / sizeof ILI9486[0]);
        madctl = (uint8_t)(MADCTL_ILI[rotation] | (bgr ? 0x08 : 0));
        break;
    case P_ST7789:
        run_table(s, ST7789, sizeof ST7789 / sizeof ST7789[0]);
        madctl = (uint8_t)(MADCTL_ST[rotation] | (bgr ? 0x08 : 0));
        break;
    case P_ST7796:
        run_table(s, ST7796, sizeof ST7796 / sizeof ST7796[0]);
        madctl = (uint8_t)(MADCTL_ST7796[rotation] | (bgr ? 0x08 : 0));
        break;
    default:
        run_table(s, GC9A01, sizeof GC9A01 / sizeof GC9A01[0]);
        madctl = MADCTL_GC[rotation];
        invert = true;                       // this glass needs it, measured
        break;
    }
    cmd(s, 0x36, &madctl, 1);
    cmd(s, invert ? 0x21 : 0x20, NULL, 0);
    cmd(s, 0x29, NULL, 0);                   // display on
    vTaskDelay(pdMS_TO_TICKS(20));

    /* where the picture sits in the ST7789's 240 x 320: the 240 x 240 glass as TFT_eSPI has it, others centred */
    s->xoff = 0;
    s->yoff = 0;
    if (s->panel == P_ST7789) {
        if (s->w == 240 && s->h == 240) {
            s->xoff = rotation == 3 ? 80 : 0;
            s->yoff = rotation == 2 ? 80 : 0;
        } else if (rotation == 0 || rotation == 2) {
            s->xoff = (240 - s->w) / 2;
            s->yoff = (320 - s->h) / 2;
        } else {
            s->xoff = (320 - s->w) / 2;
            s->yoff = (240 - s->h) / 2;
        }
        s->xoff = s->xoff < 0 ? 0 : s->xoff;
        s->yoff = s->yoff < 0 ? 0 : s->yoff;
    }
    clear(s);
    return true;
}

/* -- the SSD1306 ---------------------------------------------------------------------------------------- */

static bool oled_cmds(screen_t *s, const uint8_t *c, int n)
{
    return i2c_write(s->bus, s->addr, 0x00, c, n);   // 0x00: the bytes that follow are commands
}

static bool start_oled(owl_node *n, screen_t *s, const owl_device *dev)
{
    s->bus = i2c_bus_on(owl_device_pin(dev, "sda"), owl_device_pin(dev, "scl"));
    s->addr = (uint8_t)owl_node_option(n, s->device, "address", 60);
    if (s->bus == NULL || !i2c_probe(s->bus, s->addr)) {
        return false;
    }
    s->pages = calloc((size_t)s->w * (size_t)s->h / 8, 1);
    if (s->pages == NULL) {
        return false;
    }
    const uint8_t start[] = {
        0xAE, 0xD5, 0x80, 0xA8, (uint8_t)(s->h - 1), 0xD3, 0x00, 0x40, 0x8D, 0x14, 0x20, 0x00, 0xA1, 0xC8,
        0xDA, (uint8_t)(s->h == 64 ? 0x12 : 0x02), 0x81, 0xCF, 0xD9, 0xF1, 0xDB, 0x40, 0xA4, 0xA6, 0x2E, 0xAF,
    };
    return oled_cmds(s, start, sizeof start);
}

static void oled_show(screen_t *s)
{
    const uint8_t where[] = { 0x21, 0, (uint8_t)(s->w - 1), 0x22, 0, (uint8_t)(s->h / 8 - 1) };
    oled_cmds(s, where, sizeof where);
    size_t bytes = (size_t)s->w * (size_t)s->h / 8;
    for (size_t at = 0; at < bytes; at += 32) {
        size_t part = bytes - at < 32 ? bytes - at : 32;     // the last part may be shorter: never past the pages
        i2c_write(s->bus, s->addr, 0x40, s->pages + at, (int)part);   // 0x40: the bytes that follow are pixels
    }
}

/* The sizes a panel's memory holds, the catalog's own limits. A wiring checked by no server of ours (an older
   one, a flash gone bad) must never overflow the OLED's pages, or make a strip of no rows that clear() never
   gets past - a board that hangs there would start again into the same wiring, again and again. */
static bool size_fits(panel_t p, int w, int h)
{
    if (p == P_SSD1306) {
        return w >= 16 && w <= 128 && h >= 16 && h <= 64 && h % 8 == 0;   // whole pages of 8 rows
    }
    return w >= 16 && w <= 480 && h >= 16 && h <= 480;               // a strip holds 16 rows at the least
}

/* -- the displays of a wiring --------------------------------------------------------------------------- */

static screen_t *screen_of(int device)
{
    for (int i = 0; i < s_count; i++) {
        if (s_screen[i].device == device) {
            return &s_screen[i];
        }
    }
    return NULL;
}

static void say_state(owl_node *n, int d, const char *state)
{
    if (n->state[d] >= 0) {
        owl_values_set_text(&n->values, n->state[d], state);
    }
}

void screens_start(owl_node *n)
{
    s_node = n;
    s_count = 0;
    for (int d = 0; d < n->wiring.count; d++) {
        const owl_device *dev = &n->wiring.devices[d];
        if (n->driver[d] == NULL || n->driver[d]->kind != OWL_CAT_DISPLAY || dev->place != 0) {
            continue;
        }
        if (s_count == OWL_MAX_DISPLAYS) {
            say_state(n, d, "bad_pins");
            continue;
        }
        screen_t *s = &s_screen[s_count];
        memset(s, 0, sizeof *s);
        s->device = d;
        s->pwm = -1;
        s->brightness = 100;
        s->panel = strcmp(dev->driver, "ili9341") == 0 ? P_ILI9341
                 : strcmp(dev->driver, "ili9486") == 0 ? P_ILI9486
                 : strcmp(dev->driver, "st7789") == 0 ? P_ST7789
                 : strcmp(dev->driver, "st7796") == 0 ? P_ST7796
                 : strcmp(dev->driver, "gc9a01") == 0 ? P_GC9A01
                 : strcmp(dev->driver, "ssd1306") == 0 ? P_SSD1306 : P_NONE;
        if (!owl_node_display_size(n, d, &s->w, &s->h) || s->w <= 0 || s->h <= 0 || s->panel == P_NONE) {
            say_state(n, d, "unknown_driver");
            continue;
        }
        if (!size_fits(s->panel, s->w, s->h)) {
            say_state(n, d, "bad_size");
            ESP_LOGW(TAG, "%s (%s) %d x %d: not a size its panel has", dev->id, dev->driver, s->w, s->h);
            continue;
        }
        bool ok = s->panel == P_SSD1306 ? start_oled(n, s, dev) : start_spi(n, s, dev, (int)owl_node_option(n, d, "rotation", 0));
        s->on = ok;
        s_count++;
        int b = owl_node_value(n, d, "brightness");
        if (b >= 0) {
            owl_values_set_int(&n->values, b, 100);
        }
        say_state(n, d, ok ? "ok" : (s->panel == P_SSD1306 ? "no_answer" : "bad_pins"));
        ESP_LOGI(TAG, "%s (%s) %d x %d: %s", dev->id, dev->driver, s->w, s->h, ok ? "running" : "not started");
    }
}

void screens_stop(void)
{
    for (int i = 0; i < s_count; i++) {
        screen_t *s = &s_screen[i];
        if (s->spi != NULL) {
            spi_bus_remove_device(s->spi);
        }
        if (s->pwm >= 0) {
            pwm_give(s->pwm, s->bl);
        }
        free(s->pages);
        memset(s, 0, sizeof *s);
    }
    s_count = 0;
    if (s_bus_up) {
        spi_bus_free(s_host);
        s_bus_up = false;
        s_bus_sclk = -1;
        s_bus_mosi = -1;
    }
    heap_caps_free(s_strip);
    s_strip = NULL;
}

bool screens_frame_begin(owl_node *n, uint8_t device, uint32_t *pixels)
{
    (void)n;
    screen_t *s = screen_of(device);
    if (s == NULL || !s->on) {
        return false;
    }
    s->row = 0;
    s->fill = 0;
    s->at = 0;
    if (s->panel == P_SSD1306) {
        memset(s->pages, 0, (size_t)s->w * (size_t)s->h / 8);
    }
    *pixels = (uint32_t)(s->w * s->h);
    return true;
}

void screens_frame_pixels(uint8_t device, const uint16_t *px, size_t n)
{
    screen_t *s = screen_of(device);
    if (s == NULL || !s->on) {
        return;
    }
    if (s->panel == P_SSD1306) {
        for (size_t i = 0; i < n && s->at < (uint32_t)(s->w * s->h); i++, s->at++) {
            if (gfx_lit565(px[i])) {
                int x = (int)(s->at % (uint32_t)s->w);
                int y = (int)(s->at / (uint32_t)s->w);
                s->pages[(y / 8) * s->w + x] |= (uint8_t)(1 << (y % 8));
            }
        }
        return;
    }
    int strip = (STRIP_PIXELS / s->w) * s->w;   // whole rows
    for (size_t i = 0; i < n; i++) {
        uint16_t c = px[i];
        s_strip[s->fill++] = (uint16_t)((c >> 8) | (c << 8));   // SPI sends the high byte first
        if (s->fill == strip) {
            send_strip(s, s->fill);
            s->fill = 0;
        }
    }
}

void screens_frame_end(uint8_t device, bool kept)
{
    screen_t *s = screen_of(device);
    if (s == NULL || !s->on) {
        return;
    }
    if (s->panel == P_SSD1306) {
        if (kept) {
            oled_show(s);
        }
    } else if (s->fill > 0) {
        send_strip(s, s->fill);              // the last rows
        s->fill = 0;
    }
    if (kept && !s->shown) {
        s->shown = true;
        backlight(s);
    }
}

void screens_brightness(int device, int level)
{
    screen_t *s = screen_of(device);
    if (s == NULL || !s->on) {
        return;
    }
    s->brightness = level < 0 ? 0 : (level > 100 ? 100 : level);
    if (s->panel == P_SSD1306) {
        const uint8_t on[] = { 0xAF, 0x81, (uint8_t)(s->brightness * 255 / 100) };
        const uint8_t off[] = { 0xAE };
        oled_cmds(s, s->brightness > 0 ? on : off, s->brightness > 0 ? (int)sizeof on : (int)sizeof off);
    } else {
        backlight(s);
    }
}
