// Made by server/tools/FirmwareCatalog from catalog/drivers.json: never edit it by hand,
// run the tool again (dotnet run --project server/tools/FirmwareCatalog). The server's unit
// tests fail when this file is not the tool's output.
#include "owl_catalog.h"
#include "owl_proto.h"

static const owl_cat_pin d_dht_pins[] = {
    { "data", 0 },
};
static const owl_cat_option d_dht_options[] = {
    { "model", 22 },
    { "every", 10 },
};
static const owl_cat_value d_dht_values[] = {
    { "temperature", OWL_FLOAT, 0, "C" },
    { "humidity", OWL_FLOAT, 0, "%" },
};

static const owl_cat_pin d_ds18b20_pins[] = {
    { "data", 0 },
};
static const owl_cat_option d_ds18b20_options[] = {
    { "every", 10 },
};
static const owl_cat_value d_ds18b20_values[] = {
    { "temperature", OWL_FLOAT, 0, "C" },
};

static const owl_cat_pin d_bme280_pins[] = {
    { "sda", 0 },
    { "scl", 0 },
};
static const owl_cat_option d_bme280_options[] = {
    { "address", 118 },
    { "every", 10 },
};
static const owl_cat_value d_bme280_values[] = {
    { "temperature", OWL_FLOAT, 0, "C" },
    { "humidity", OWL_FLOAT, 0, "%" },
    { "pressure", OWL_FLOAT, 0, "hPa" },
};

static const owl_cat_pin d_sht3x_pins[] = {
    { "sda", 0 },
    { "scl", 0 },
};
static const owl_cat_option d_sht3x_options[] = {
    { "address", 68 },
    { "every", 10 },
};
static const owl_cat_value d_sht3x_values[] = {
    { "temperature", OWL_FLOAT, 0, "C" },
    { "humidity", OWL_FLOAT, 0, "%" },
};

static const owl_cat_pin d_bh1750_pins[] = {
    { "sda", 0 },
    { "scl", 0 },
};
static const owl_cat_option d_bh1750_options[] = {
    { "address", 35 },
    { "every", 5 },
};
static const owl_cat_value d_bh1750_values[] = {
    { "light", OWL_FLOAT, 0, "lx" },
};

static const owl_cat_pin d_ccs811_pins[] = {
    { "sda", 0 },
    { "scl", 0 },
};
static const owl_cat_option d_ccs811_options[] = {
    { "address", 90 },
    { "every", 10 },
};
static const owl_cat_value d_ccs811_values[] = {
    { "eco2", OWL_INT, 0, "ppm" },
    { "tvoc", OWL_INT, 0, "ppb" },
};

static const owl_cat_pin d_hdc1080_pins[] = {
    { "sda", 0 },
    { "scl", 0 },
};
static const owl_cat_option d_hdc1080_options[] = {
    { "address", 64 },
    { "every", 10 },
};
static const owl_cat_value d_hdc1080_values[] = {
    { "temperature", OWL_FLOAT, 0, "C" },
    { "humidity", OWL_FLOAT, 0, "%" },
};

static const owl_cat_pin d_ads1x15_pins[] = {
    { "sda", 0 },
    { "scl", 0 },
};
static const owl_cat_option d_ads1x15_options[] = {
    { "address", 72 },
    { "channel", 0 },
    { "range", 0 },
    { "every", 5 },
};
static const owl_cat_value d_ads1x15_values[] = {
    { "volts", OWL_FLOAT, 0, "V" },
};

static const owl_cat_pin d_analog_pins[] = {
    { "in", 0 },
};
static const owl_cat_option d_analog_options[] = {
    { "every", 5 },
};
static const owl_cat_value d_analog_values[] = {
    { "raw", OWL_INT, 0, "" },
    { "volts", OWL_FLOAT, 0, "V" },
};

static const owl_cat_pin d_button_pins[] = {
    { "in", 0 },
};
static const owl_cat_option d_button_options[] = {
    { "pull", 1 },
    { "invert", 1 },
};
static const owl_cat_value d_button_values[] = {
    { "pressed", OWL_BOOL, 0, "" },
    { "presses", OWL_INT, 0, "" },
};

static const owl_cat_pin d_motion_pins[] = {
    { "in", 0 },
};
static const owl_cat_value d_motion_values[] = {
    { "motion", OWL_BOOL, 0, "" },
};

static const owl_cat_pin d_relay_pins[] = {
    { "out", 0 },
};
static const owl_cat_option d_relay_options[] = {
    { "invert", 0 },
    { "safe", 0 },
};
static const owl_cat_value d_relay_values[] = {
    { "on", OWL_BOOL, 1, "" },
};

static const owl_cat_pin d_led_pins[] = {
    { "out", 0 },
};
static const owl_cat_option d_led_options[] = {
    { "invert", 0 },
    { "hz", 5000 },
};
static const owl_cat_value d_led_values[] = {
    { "level", OWL_INT, 1, "%" },
};

static const owl_cat_pin d_ws2812_pins[] = {
    { "data", 0 },
};
static const owl_cat_option d_ws2812_options[] = {
    { "count", 1 },
};
static const owl_cat_value d_ws2812_values[] = {
    { "color", OWL_TEXT, 1, "" },
    { "level", OWL_INT, 1, "%" },
};

static const owl_cat_pin d_buzzer_pins[] = {
    { "out", 0 },
};
static const owl_cat_option d_buzzer_options[] = {
    { "hz", 2000 },
};
static const owl_cat_value d_buzzer_values[] = {
    { "beep", OWL_INT, 1, "ms" },
};

static const owl_cat_pin d_servo_pins[] = {
    { "out", 0 },
};
static const owl_cat_value d_servo_values[] = {
    { "angle", OWL_INT, 1, "deg" },
};

static const owl_cat_pin d_ili9341_pins[] = {
    { "sclk", 0 },
    { "mosi", 0 },
    { "cs", 0 },
    { "dc", 0 },
    { "rst", 1 },
    { "bl", 1 },
};
static const owl_cat_option d_ili9341_options[] = {
    { "width", 320 },
    { "height", 240 },
    { "rotation", 1 },
    { "invert", 0 },
    { "bgr", 1 },
    { "mhz", 40 },
};
static const owl_cat_value d_ili9341_values[] = {
    { "brightness", OWL_INT, 1, "%" },
};

static const owl_cat_pin d_ili9486_pins[] = {
    { "sclk", 0 },
    { "mosi", 0 },
    { "cs", 0 },
    { "dc", 0 },
    { "rst", 1 },
    { "bl", 1 },
};
static const owl_cat_option d_ili9486_options[] = {
    { "width", 480 },
    { "height", 320 },
    { "rotation", 1 },
    { "invert", 0 },
    { "bgr", 1 },
    { "mhz", 26 },
};
static const owl_cat_value d_ili9486_values[] = {
    { "brightness", OWL_INT, 1, "%" },
};

static const owl_cat_pin d_st7796_pins[] = {
    { "sclk", 0 },
    { "mosi", 0 },
    { "cs", 0 },
    { "dc", 0 },
    { "rst", 1 },
    { "bl", 1 },
};
static const owl_cat_option d_st7796_options[] = {
    { "width", 480 },
    { "height", 320 },
    { "rotation", 1 },
    { "invert", 0 },
    { "bgr", 1 },
    { "mhz", 40 },
};
static const owl_cat_value d_st7796_values[] = {
    { "brightness", OWL_INT, 1, "%" },
};

static const owl_cat_pin d_st7789_pins[] = {
    { "sclk", 0 },
    { "mosi", 0 },
    { "cs", 1 },
    { "dc", 0 },
    { "rst", 1 },
    { "bl", 1 },
};
static const owl_cat_option d_st7789_options[] = {
    { "width", 240 },
    { "height", 240 },
    { "rotation", 0 },
    { "invert", 1 },
    { "bgr", 0 },
    { "mhz", 40 },
};
static const owl_cat_value d_st7789_values[] = {
    { "brightness", OWL_INT, 1, "%" },
};

static const owl_cat_pin d_gc9a01_pins[] = {
    { "sclk", 0 },
    { "mosi", 0 },
    { "cs", 0 },
    { "dc", 0 },
    { "rst", 1 },
    { "bl", 1 },
};
static const owl_cat_option d_gc9a01_options[] = {
    { "rotation", 0 },
    { "mhz", 40 },
};
static const owl_cat_value d_gc9a01_values[] = {
    { "brightness", OWL_INT, 1, "%" },
};

static const owl_cat_pin d_ssd1306_pins[] = {
    { "sda", 0 },
    { "scl", 0 },
};
static const owl_cat_option d_ssd1306_options[] = {
    { "address", 60 },
    { "height", 64 },
};
static const owl_cat_value d_ssd1306_values[] = {
    { "brightness", OWL_INT, 1, "%" },
};

static const owl_cat_pin d_partner_pins[] = {
    { "tx", 0 },
    { "rx", 0 },
};
static const owl_cat_option d_partner_options[] = {
    { "board", 1 },
    { "baud", 115200 },
};
static const owl_cat_value d_partner_values[] = {
    { "online", OWL_BOOL, 0, "" },
};

const owl_cat_driver owl_catalog[] = {
    { "dht", OWL_CAT_SENSOR,
      d_dht_pins, 1, d_dht_options, 2, d_dht_values, 2,
      0, 0, 0, 0 },
    { "ds18b20", OWL_CAT_SENSOR,
      d_ds18b20_pins, 1, d_ds18b20_options, 1, d_ds18b20_values, 1,
      0, 0, 0, 0 },
    { "bme280", OWL_CAT_SENSOR,
      d_bme280_pins, 2, d_bme280_options, 2, d_bme280_values, 3,
      0, 0, 0, 0 },
    { "sht3x", OWL_CAT_SENSOR,
      d_sht3x_pins, 2, d_sht3x_options, 2, d_sht3x_values, 2,
      0, 0, 0, 0 },
    { "bh1750", OWL_CAT_SENSOR,
      d_bh1750_pins, 2, d_bh1750_options, 2, d_bh1750_values, 1,
      0, 0, 0, 0 },
    { "ccs811", OWL_CAT_SENSOR,
      d_ccs811_pins, 2, d_ccs811_options, 2, d_ccs811_values, 2,
      0, 0, 0, 0 },
    { "hdc1080", OWL_CAT_SENSOR,
      d_hdc1080_pins, 2, d_hdc1080_options, 2, d_hdc1080_values, 2,
      0, 0, 0, 0 },
    { "ads1x15", OWL_CAT_SENSOR,
      d_ads1x15_pins, 2, d_ads1x15_options, 4, d_ads1x15_values, 1,
      0, 0, 0, 0 },
    { "analog", OWL_CAT_SENSOR,
      d_analog_pins, 1, d_analog_options, 1, d_analog_values, 2,
      0, 0, 0, 0 },
    { "button", OWL_CAT_SENSOR,
      d_button_pins, 1, d_button_options, 2, d_button_values, 2,
      0, 0, 0, 0 },
    { "motion", OWL_CAT_SENSOR,
      d_motion_pins, 1, NULL, 0, d_motion_values, 1,
      0, 0, 0, 0 },
    { "relay", OWL_CAT_ACTUATOR,
      d_relay_pins, 1, d_relay_options, 2, d_relay_values, 1,
      0, 0, 0, 0 },
    { "led", OWL_CAT_ACTUATOR,
      d_led_pins, 1, d_led_options, 2, d_led_values, 1,
      0, 0, 0, 0 },
    { "ws2812", OWL_CAT_ACTUATOR,
      d_ws2812_pins, 1, d_ws2812_options, 1, d_ws2812_values, 2,
      0, 0, 0, 0 },
    { "buzzer", OWL_CAT_ACTUATOR,
      d_buzzer_pins, 1, d_buzzer_options, 1, d_buzzer_values, 1,
      0, 0, 0, 0 },
    { "servo", OWL_CAT_ACTUATOR,
      d_servo_pins, 1, NULL, 0, d_servo_values, 1,
      0, 0, 0, 0 },
    { "ili9341", OWL_CAT_DISPLAY,
      d_ili9341_pins, 6, d_ili9341_options, 6, d_ili9341_values, 1,
      0, 0, 0, 0 },
    { "ili9486", OWL_CAT_DISPLAY,
      d_ili9486_pins, 6, d_ili9486_options, 6, d_ili9486_values, 1,
      0, 0, 0, 0 },
    { "st7796", OWL_CAT_DISPLAY,
      d_st7796_pins, 6, d_st7796_options, 6, d_st7796_values, 1,
      0, 0, 0, 0 },
    { "st7789", OWL_CAT_DISPLAY,
      d_st7789_pins, 6, d_st7789_options, 6, d_st7789_values, 1,
      0, 0, 0, 0 },
    { "gc9a01", OWL_CAT_DISPLAY,
      d_gc9a01_pins, 6, d_gc9a01_options, 2, d_gc9a01_values, 1,
      240, 240, 1, 0 },
    { "ssd1306", OWL_CAT_DISPLAY,
      d_ssd1306_pins, 2, d_ssd1306_options, 2, d_ssd1306_values, 1,
      128, 64, 0, 1 },
    { "partner", OWL_CAT_LINK,
      d_partner_pins, 2, d_partner_options, 2, d_partner_values, 1,
      0, 0, 0, 0 },
};

const int owl_catalog_count = 23;
