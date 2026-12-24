/* the touch, two kinds:
 *   XPT2046, resistive (the CYDs): bit-banged on its own pins on the 2.8", a second device on the
 *     screen's SPI bus on the 3.5". the pressure is read first, a light press counts as nothing, or
 *     the panel invents taps; then five reads an axis and the middle one. a press counts once two
 *     reads in a row say so: one alone was found to be the chip's noise
 *   CST816, capacitive (the round board): on I2C, the first finger from register 0x02 on
 * cut from OWLOS Flight Radar's firmware/main/touch.c (MIT) */
#include "touch.h"
#include "board.h"
#include "esp_log.h"

static const char *TAG = "touch";

#if TOUCH_XPT2046 || TOUCH_XPT2046_SPI
#include "driver/gpio.h"

#define Z_MIN 350                   /* below this it is not a press */

#if TOUCH_XPT2046
#include "esp_rom_sys.h"
#define TOUCH_WHERE "on its own pins"

static void chip_select(int on)
{
    gpio_set_level(PIN_T_CS, !on);
}

/* a command byte out, then 16 bits in: a busy bit, 12 data bits, 3 zeros */
static int xfer(uint8_t cmd)
{
    for (int i = 7; i >= 0; i--) {
        gpio_set_level(PIN_T_MOSI, (cmd >> i) & 1);
        esp_rom_delay_us(1);
        gpio_set_level(PIN_T_CLK, 1);
        esp_rom_delay_us(1);
        gpio_set_level(PIN_T_CLK, 0);
    }
    gpio_set_level(PIN_T_MOSI, 0);
    unsigned v = 0;
    for (int i = 0; i < 16; i++) {
        esp_rom_delay_us(1);
        gpio_set_level(PIN_T_CLK, 1);
        esp_rom_delay_us(1);
        v = (v << 1) | (unsigned)gpio_get_level(PIN_T_MISO);
        gpio_set_level(PIN_T_CLK, 0);
    }
    return (int)((v >> 3) & 0xFFF);
}

static void bus_init(void)
{
    gpio_config_t out = {
        .pin_bit_mask = (1ULL << PIN_T_CLK) | (1ULL << PIN_T_MOSI) | (1ULL << PIN_T_CS),
        .mode = GPIO_MODE_OUTPUT,
    };
    gpio_config(&out);
    gpio_config_t in = {
        .pin_bit_mask = (1ULL << PIN_T_MISO) | (1ULL << PIN_T_IRQ),
        .mode = GPIO_MODE_INPUT,
    };
    gpio_config(&in);
    gpio_set_level(PIN_T_CLK, 0);
    gpio_set_level(PIN_T_CS, 1);
}

#else
#include "driver/spi_master.h"
#include "lcd.h"
#define TOUCH_WHERE "on the screen's bus"

static spi_device_handle_t s_dev;

static void chip_select(int on)
{
    (void)on;                         /* the SPI driver selects it for every transfer */
}

static int xfer(uint8_t cmd)
{
    spi_transaction_t t = { .length = 24, .flags = SPI_TRANS_USE_TXDATA | SPI_TRANS_USE_RXDATA };
    t.tx_data[0] = cmd;
    /* the bus is the screen's too: the strip going out goes first. waiting for the bus in the SPI
     * driver's own lock was found to hang */
    lcd_wait_idle();
    if (!s_dev || spi_device_polling_transmit(s_dev, &t) != ESP_OK) {
        return 0;
    }
    return (int)((((unsigned)t.rx_data[1] << 8 | t.rx_data[2]) >> 3) & 0xFFF);
}

/* after lcd_init: the bus is the screen's, the touch joins it */
static void bus_init(void)
{
    spi_device_interface_config_t dev = {
        .clock_speed_hz = 2 * 1000 * 1000,   /* the XPT2046 wants it slow */
        .mode = 0,
        .spics_io_num = PIN_T_CS,
        .queue_size = 1,
    };
    if (spi_bus_add_device(SPI2_HOST, &dev, &s_dev) != ESP_OK) {
        ESP_LOGE(TAG, "the XPT2046 was not added to the bus");
    }
    gpio_config_t in = { .pin_bit_mask = 1ULL << PIN_T_IRQ, .mode = GPIO_MODE_INPUT };
    gpio_config(&in);
}
#endif

static int median5(int *v)
{
    for (int i = 1; i < 5; i++) {
        for (int j = i; j > 0 && v[j - 1] > v[j]; j--) {
            int t = v[j];
            v[j] = v[j - 1];
            v[j - 1] = t;
        }
    }
    return v[2];
}

void tp_init(void)
{
    bus_init();
    chip_select(1);
    xfer(0xD0);                       /* power down with the pen interrupt on */
    chip_select(0);
    ESP_LOGI(TAG, "XPT2046 " TOUCH_WHERE);
}

int tp_read(int *rx, int *ry)
{
    static int was;                   /* the read before said pressed */
    /* the chip pulls its pen interrupt low while the panel is pressed: high, and nothing was before,
     * there is no need to ask it (on the 3.5" that keeps the touch off the screen's bus) */
    if (gpio_get_level(PIN_T_IRQ) && !was) {
        return 0;
    }
    chip_select(1);
    int z1 = xfer(0xB1);
    int z2 = xfer(0xC1);
    int pressed = z1 > 0 && z1 + 4095 - z2 >= Z_MIN;
    if (pressed) {
        int xs[5], ys[5];
        for (int i = 0; i < 5; i++) {
            xs[i] = xfer(0xD1);
        }
        for (int i = 0; i < 5; i++) {
            ys[i] = xfer(0x91);
        }
        *rx = median5(xs);
        *ry = median5(ys);
        pressed = *rx > 50 && *rx < 4050 && *ry > 50 && *ry < 4050;   /* the very edge is junk */
    }
    xfer(0xD0);                       /* power down, the pen interrupt on again */
    chip_select(0);
    const int sure = pressed && was;
    was = pressed;
    return sure;
}

#elif TOUCH_CST816
#include "i2c_bus.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"

static i2c_master_dev_handle_t s_dev;

void tp_init(void)
{
    vTaskDelay(pdMS_TO_TICKS(50));    /* the expander let it out of reset in lcd_init: a moment to wake */
    if (!i2c_probe(CST816_ADDR)) {
        ESP_LOGW(TAG, "nothing at 0x%02x, going on without touch", CST816_ADDR);
        return;
    }
    s_dev = i2c_dev(CST816_ADDR);
    /* it dozes off after a few idle seconds and then ignores I2C until touched: 0xFE = 1 keeps it awake */
    const uint8_t awake[2] = { 0xFE, 0x01 };
    i2c_master_transmit(s_dev, awake, 2, 50);
    ESP_LOGI(TAG, "CST816 at 0x%02x", CST816_ADDR);
}

int tp_read(int *rx, int *ry)
{
    if (!s_dev) {
        return 0;
    }
    uint8_t reg = 0x02;
    uint8_t b[5];                     /* fingers, X high, X low, Y high, Y low */
    if (i2c_master_transmit_receive(s_dev, &reg, 1, b, sizeof b, 20) != ESP_OK) {
        return 0;
    }
    if ((b[0] & 0x0F) == 0) {
        return 0;
    }
    *rx = ((b[1] & 0x0F) << 8) | b[2];
    *ry = ((b[3] & 0x0F) << 8) | b[4];
    return 1;
}
#endif
