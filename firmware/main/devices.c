// The wiring's sensors and actuators (catalog/drivers.json): each device's driver started on its pins with
// its options, read on its own clock, its writable values carried out the moment the server sets them. A
// device that does not answer says so in its `state` and is asked again on its clock; the others go on.
// Displays are screens.c's; a partner board on a UART (step 11 of the plan) says no_answer for now. A
// CCS811 is told the temperature and humidity of another sensor of the wiring, and says warming_up while
// its numbers settle.
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "board.h"
#include "driver/gpio.h"
#include "driver/ledc.h"
#include "driver/rmt_encoder.h"
#include "driver/rmt_tx.h"
#include "esp_adc/adc_cali.h"
#include "esp_adc/adc_cali_scheme.h"
#include "esp_adc/adc_oneshot.h"
#include "esp_log.h"
#include "esp_timer.h"
#include "sensors.h"
#include "soc/soc_caps.h"

static const char *TAG = "devices";

typedef enum {
    K_NONE, K_DHT, K_DS18B20, K_BME280, K_SHT3X, K_BH1750, K_CCS811, K_HDC1080, K_ADS1X15, K_ANALOG,
    K_BUTTON, K_MOTION,
    K_RELAY, K_LED, K_WS2812, K_BUZZER, K_SERVO, K_PARTNER, K_DISPLAY,
} kind_t;

typedef struct {
    kind_t kind;
    bool on;                                 // its pins are set up: it runs
    int pin;                                 // its one pin (data, in, out); -1 for I2C
    i2c_bus *bus;
    uint8_t addr;
    uint64_t next;                           // its next reading
    uint32_t every;                          // ms between readings
    int fails;                               // readings in a row that did not come
    uint64_t good;                           // its last reading that came; 0: none yet
    bool begun;                              // an I2C sensor answered its start
    bool asked;                              // a measurement asked for, to be read on the next turn
    bool invert;
    int model;
    int level;                               // button, motion: the pin's last level
    int stable;                              // the level taken, 30 ms unchanged
    uint64_t moved;
    int32_t presses;
    int pwm;                                 // its LEDC channel; -1: none
    int bits;
    uint64_t beep_until;
    bool safe;                               // relay: on at the start and when the server is gone
    rmt_channel_handle_t rmt;
    rmt_encoder_handle_t enc;
    uint8_t *grb;
    int count;
    bme_cal cal;
    int channel;                             // ADS1x15: its input, A0..A3
    int range;                               // ADS1x15: its full scale, 0..5
    uint64_t warm;                           // CCS811: its numbers are settled from here on
    uint64_t told;                           // CCS811: when it was last told the air it counts in
    int waits;                               // CCS811: reads in a row with no new result
    adc_channel_t adc;
    adc_cali_handle_t cali;
} run_t;

static run_t s_run[OWL_MAX_DEVICES];
static adc_oneshot_unit_handle_t s_adc1;
static bool s_online;
static bool s_losing;                        // the session ended and has not come back yet
static uint64_t s_lost_at;                   // when it ended
/* The server is gone once its session has been away this long, as the server counts a controller offline
 * (Things:OnlineSeconds): a restarted server or a WiFi that drops for seconds leaves the relays as they are. */
#define SERVER_GONE_MS 60000u

/* -- PWM (LEDC): a timer per frequency, a channel per pin; screens.c takes its backlights here too -------- */

typedef struct {
    int hz;
    int bits;
    int users;
} pwm_timer_t;

static pwm_timer_t s_timers[LEDC_TIMER_MAX];
static int s_channel_timer[SOC_LEDC_CHANNEL_NUM];
static bool s_channel_used[SOC_LEDC_CHANNEL_NUM];

int pwm_take(int gpio, int hz, int bits, bool invert)
{
    if (!GPIO_IS_VALID_OUTPUT_GPIO(gpio)) {
        return -1;
    }
    int t = -1;
    for (int i = 0; i < LEDC_TIMER_MAX && t < 0; i++) {
        if (s_timers[i].users > 0 && s_timers[i].hz == hz && s_timers[i].bits == bits) {
            t = i;
        }
    }
    for (int i = 0; i < LEDC_TIMER_MAX && t < 0; i++) {
        if (s_timers[i].users == 0) {
            ledc_timer_config_t tc = {
                .speed_mode = LEDC_LOW_SPEED_MODE,
                .duty_resolution = (ledc_timer_bit_t)bits,
                .timer_num = (ledc_timer_t)i,
                .freq_hz = (uint32_t)hz,
                .clk_cfg = LEDC_AUTO_CLK,
            };
            if (ledc_timer_config(&tc) != ESP_OK) {
                return -1;
            }
            s_timers[i].hz = hz;
            s_timers[i].bits = bits;
            t = i;
        }
    }
    int ch = -1;
    for (int i = 0; i < SOC_LEDC_CHANNEL_NUM && ch < 0; i++) {
        if (!s_channel_used[i]) {
            ch = i;
        }
    }
    if (t < 0 || ch < 0) {
        return -1;
    }
    ledc_channel_config_t cc = {
        .gpio_num = gpio,
        .speed_mode = LEDC_LOW_SPEED_MODE,
        .channel = (ledc_channel_t)ch,
        .timer_sel = (ledc_timer_t)t,
        .duty = 0,
        .hpoint = 0,
        .flags.output_invert = invert ? 1 : 0,
    };
    if (ledc_channel_config(&cc) != ESP_OK) {
        return -1;
    }
    s_timers[t].users++;
    s_channel_used[ch] = true;
    s_channel_timer[ch] = t;
    return ch;
}

void pwm_duty(int ch, uint32_t duty)
{
    if (ch >= 0) {
        ledc_set_duty(LEDC_LOW_SPEED_MODE, (ledc_channel_t)ch, duty);
        ledc_update_duty(LEDC_LOW_SPEED_MODE, (ledc_channel_t)ch);
    }
}

void pwm_give(int ch, int gpio)
{
    if (ch < 0 || !s_channel_used[ch]) {
        return;
    }
    ledc_stop(LEDC_LOW_SPEED_MODE, (ledc_channel_t)ch, 0);
    s_channel_used[ch] = false;
    s_timers[s_channel_timer[ch]].users--;
    gpio_reset_pin(gpio);
}

/* -- values -------------------------------------------------------------------------------------------- */

static void say_state(owl_node *n, int d, const char *state)
{
    if (n->state[d] >= 0) {
        owl_values_set_text(&n->values, n->state[d], state);
    }
}

static void set_float(owl_node *n, int d, const char *name, float v)
{
    int i = owl_node_value(n, d, name);
    if (i >= 0 && isfinite(v)) {
        owl_values_set_float(&n->values, i, roundf(v * 100.0f) / 100.0f);   // two decimals: no report for noise below them
    }
}

static void set_int(owl_node *n, int d, const char *name, int32_t v)
{
    int i = owl_node_value(n, d, name);
    if (i >= 0) {
        owl_values_set_int(&n->values, i, v);
    }
}

static void set_bool(owl_node *n, int d, const char *name, bool v)
{
    int i = owl_node_value(n, d, name);
    if (i >= 0) {
        owl_values_set_bool(&n->values, i, v);
    }
}

static const owl_value *value_of(owl_node *n, int d, const char *name)
{
    int i = owl_node_value(n, d, name);
    return i >= 0 ? &n->values.items[i] : NULL;
}

/* a reading came, or did not: three in a row that did not come is a sensor that does not answer */
static void reading(owl_node *n, int d, run_t *r, uint64_t now, bool ok)
{
    if (ok) {
        r->fails = 0;
        r->good = now;
        say_state(n, d, "ok");
    } else if (++r->fails >= 3) {
        say_state(n, d, "no_answer");
        r->begun = false;                    // started again from the beginning: it may have been plugged back
    }
}

/* -- actuators ----------------------------------------------------------------------------------------- */

static void relay_set(owl_node *n, int d, run_t *r, bool on)
{
    gpio_set_level(r->pin, (on != r->invert) ? 1 : 0);
    set_bool(n, d, "on", on);
}

static void ws_show(owl_node *n, int d, run_t *r)
{
    const owl_value *color = value_of(n, d, "color");
    const owl_value *level = value_of(n, d, "level");
    unsigned rgb = 0;
    if (color != NULL && color->text[0] == '#' && strlen(color->text) == 7) {
        rgb = (unsigned)strtoul(color->text + 1, NULL, 16);
    }
    int pct = level != NULL ? level->v.i : 0;
    pct = pct < 0 ? 0 : (pct > 100 ? 100 : pct);
    uint8_t red = (uint8_t)(((rgb >> 16) & 255) * (unsigned)pct / 100);
    uint8_t green = (uint8_t)(((rgb >> 8) & 255) * (unsigned)pct / 100);
    uint8_t blue = (uint8_t)((rgb & 255) * (unsigned)pct / 100);
    rmt_tx_wait_all_done(r->rmt, 50);       // the last one out first: its bytes are read while it goes
    for (int i = 0; i < r->count; i++) {
        r->grb[i * 3] = green;               // the LEDs take green, red, blue
        r->grb[i * 3 + 1] = red;
        r->grb[i * 3 + 2] = blue;
    }
    const rmt_transmit_config_t once = { .loop_count = 0 };
    rmt_transmit(r->rmt, r->enc, r->grb, (size_t)r->count * 3, &once);
}

static uint32_t full(const run_t *r)
{
    return 1u << r->bits;
}

/* the servo's pulse: 544 to 2400 us for 0 to 180 degrees (the Arduino Servo's own), 50 a second */
static uint32_t servo_duty(int angle)
{
    angle = angle < 0 ? 0 : (angle > 180 ? 180 : angle);
    uint32_t us = 544 + (uint32_t)angle * (2400 - 544) / 180;
    return us * 16384 / 20000;
}

/* -- starting and stopping ------------------------------------------------------------------------------ */

static kind_t kind_of(const char *driver)
{
    static const struct {
        const char *id;
        kind_t kind;
    } kinds[] = {
        { "dht", K_DHT }, { "ds18b20", K_DS18B20 }, { "bme280", K_BME280 }, { "sht3x", K_SHT3X },
        { "bh1750", K_BH1750 }, { "ccs811", K_CCS811 }, { "hdc1080", K_HDC1080 }, { "ads1x15", K_ADS1X15 },
        { "analog", K_ANALOG }, { "button", K_BUTTON }, { "motion", K_MOTION },
        { "relay", K_RELAY }, { "led", K_LED }, { "ws2812", K_WS2812 }, { "buzzer", K_BUZZER },
        { "servo", K_SERVO }, { "partner", K_PARTNER },
    };
    for (size_t i = 0; i < sizeof kinds / sizeof kinds[0]; i++) {
        if (strcmp(kinds[i].id, driver) == 0) {
            return kinds[i].kind;
        }
    }
    return K_NONE;
}

static bool input_pin(int pin, int pull)
{
    if (!GPIO_IS_VALID_GPIO(pin)) {
        return false;
    }
    gpio_reset_pin(pin);
    gpio_set_direction(pin, GPIO_MODE_INPUT);
    gpio_set_pull_mode(pin, pull == 1 ? GPIO_PULLUP_ONLY : (pull == 2 ? GPIO_PULLDOWN_ONLY : GPIO_FLOATING));
    return true;
}

static bool start_one(owl_node *n, int d, run_t *r, uint64_t now)
{
    const owl_device *dev = &n->wiring.devices[d];
    r->every = (uint32_t)owl_node_option(n, d, "every", 10) * 1000;
    r->next = now + 500;                     // the first reading half a second on: the sensor's own start
    r->pwm = -1;
    r->pin = -1;
    switch (r->kind) {
    case K_DHT:
    case K_DS18B20:
        r->pin = owl_device_pin(dev, "data");
        if (!GPIO_IS_VALID_OUTPUT_GPIO(r->pin)) {
            return false;
        }
        r->model = (int)owl_node_option(n, d, "model", 22);
        if (r->kind == K_DHT) {
            dht_pin(r->pin);
            r->next = now + 2000;            // a DHT wants two seconds after its power comes
        } else {
            ds_pin(r->pin);
        }
        return true;
    case K_BME280:
    case K_SHT3X:
    case K_BH1750:
    case K_CCS811:
    case K_HDC1080:
    case K_ADS1X15:
        r->bus = i2c_bus_on(owl_device_pin(dev, "sda"), owl_device_pin(dev, "scl"));
        r->addr = (uint8_t)owl_node_option(n, d, "address", 0);
        r->channel = (int)owl_node_option(n, d, "channel", 0);
        r->range = (int)owl_node_option(n, d, "range", 0);
        return r->bus != NULL && r->addr != 0;
    case K_ANALOG: {
        r->pin = owl_device_pin(dev, "in");
        adc_unit_t unit;
        if (adc_oneshot_io_to_channel(r->pin, &unit, &r->adc) != ESP_OK || unit != ADC_UNIT_1) {
            return false;                    // ADC2 is the WiFi's
        }
        if (s_adc1 == NULL) {
            adc_oneshot_unit_init_cfg_t uc = { .unit_id = ADC_UNIT_1 };
            if (adc_oneshot_new_unit(&uc, &s_adc1) != ESP_OK) {
                return false;
            }
        }
        adc_oneshot_chan_cfg_t cc = { .atten = ADC_ATTEN_DB_12, .bitwidth = ADC_BITWIDTH_DEFAULT };
        if (adc_oneshot_config_channel(s_adc1, r->adc, &cc) != ESP_OK) {
            return false;
        }
        r->cali = NULL;
#if ADC_CALI_SCHEME_CURVE_FITTING_SUPPORTED
        adc_cali_curve_fitting_config_t cf = { .unit_id = ADC_UNIT_1, .chan = r->adc, .atten = ADC_ATTEN_DB_12, .bitwidth = ADC_BITWIDTH_DEFAULT };
        adc_cali_create_scheme_curve_fitting(&cf, &r->cali);
#elif ADC_CALI_SCHEME_LINE_FITTING_SUPPORTED
        adc_cali_line_fitting_config_t lf = { .unit_id = ADC_UNIT_1, .atten = ADC_ATTEN_DB_12, .bitwidth = ADC_BITWIDTH_DEFAULT };
        adc_cali_create_scheme_line_fitting(&lf, &r->cali);
#endif
        return true;
    }
    case K_BUTTON:
    case K_MOTION:
        r->pin = owl_device_pin(dev, "in");
        r->invert = r->kind == K_BUTTON && owl_node_option(n, d, "invert", 1) == 1;
        if (!input_pin(r->pin, r->kind == K_BUTTON ? (int)owl_node_option(n, d, "pull", 1) : 2)) {
            return false;
        }
        r->level = gpio_get_level(r->pin);
        r->stable = r->level;
        r->moved = now;
        if (r->kind == K_BUTTON) {
            set_bool(n, d, "pressed", (r->stable == 0) == r->invert);
            set_int(n, d, "presses", 0);
        } else {
            set_bool(n, d, "motion", r->stable == 1);
        }
        return true;
    case K_RELAY:
        r->pin = owl_device_pin(dev, "out");
        if (!GPIO_IS_VALID_OUTPUT_GPIO(r->pin)) {
            return false;
        }
        r->invert = owl_node_option(n, d, "invert", 0) == 1;
        r->safe = owl_node_option(n, d, "safe", 0) == 1;
        gpio_reset_pin(r->pin);
        gpio_set_direction(r->pin, GPIO_MODE_OUTPUT);
        relay_set(n, d, r, r->safe);
        return true;
    case K_LED:
        r->pin = owl_device_pin(dev, "out");
        r->bits = 10;
        r->pwm = pwm_take(r->pin, (int)owl_node_option(n, d, "hz", 5000), r->bits, owl_node_option(n, d, "invert", 0) == 1);
        set_int(n, d, "level", 0);
        return r->pwm >= 0;
    case K_BUZZER:
        r->pin = owl_device_pin(dev, "out");
        r->bits = 10;
        r->pwm = pwm_take(r->pin, (int)owl_node_option(n, d, "hz", 2000), r->bits, false);
        set_int(n, d, "beep", 0);
        return r->pwm >= 0;
    case K_SERVO:
        r->pin = owl_device_pin(dev, "out");
        r->bits = 14;
        r->pwm = pwm_take(r->pin, 50, r->bits, false);
        if (r->pwm < 0) {
            return false;
        }
        pwm_duty(r->pwm, servo_duty(90));
        set_int(n, d, "angle", 90);
        return true;
    case K_WS2812: {
        r->pin = owl_device_pin(dev, "data");
        r->count = (int)owl_node_option(n, d, "count", 1);
        r->count = r->count < 1 ? 1 : (r->count > 300 ? 300 : r->count);
        if (!GPIO_IS_VALID_OUTPUT_GPIO(r->pin)) {
            return false;
        }
        r->grb = calloc((size_t)r->count, 3);
        rmt_tx_channel_config_t ch = {
            .gpio_num = r->pin,
            .clk_src = RMT_CLK_SRC_DEFAULT,
            .resolution_hz = 10 * 1000 * 1000,                 // a tick is 0.1 us
            .mem_block_symbols = SOC_RMT_MEM_WORDS_PER_CHANNEL,
            .trans_queue_depth = 1,
        };
        rmt_bytes_encoder_config_t bits = {
            .bit0 = { .level0 = 1, .duration0 = 3, .level1 = 0, .duration1 = 9 },
            .bit1 = { .level0 = 1, .duration0 = 9, .level1 = 0, .duration1 = 3 },
            .flags.msb_first = 1,
        };
        if (r->grb == NULL || rmt_new_tx_channel(&ch, &r->rmt) != ESP_OK) {
            return false;
        }
        if (rmt_new_bytes_encoder(&bits, &r->enc) != ESP_OK || rmt_enable(r->rmt) != ESP_OK) {
            return false;
        }
        int ci = owl_node_value(n, d, "color");
        if (ci >= 0) {
            owl_values_set_text(&n->values, ci, "#ffffff");
        }
        set_int(n, d, "level", 0);
        ws_show(n, d, r);
        return true;
    }
    default:
        return false;
    }
}

static void stop_one(run_t *r)
{
    switch (r->kind) {
    case K_LED:
    case K_BUZZER:
    case K_SERVO:
        pwm_give(r->pwm, r->pin);
        break;
    case K_WS2812:
        if (r->rmt != NULL) {
            rmt_tx_wait_all_done(r->rmt, 50);
            rmt_disable(r->rmt);
            rmt_del_channel(r->rmt);
        }
        if (r->enc != NULL) {
            rmt_del_encoder(r->enc);
        }
        free(r->grb);
        gpio_reset_pin(r->pin);
        break;
    case K_ANALOG:
#if ADC_CALI_SCHEME_CURVE_FITTING_SUPPORTED
        if (r->cali != NULL) {
            adc_cali_delete_scheme_curve_fitting(r->cali);
        }
#elif ADC_CALI_SCHEME_LINE_FITTING_SUPPORTED
        if (r->cali != NULL) {
            adc_cali_delete_scheme_line_fitting(r->cali);
        }
#endif
        break;
    case K_DHT:
    case K_DS18B20:
    case K_BUTTON:
    case K_MOTION:
    case K_RELAY:
        if (GPIO_IS_VALID_GPIO(r->pin)) {
            gpio_reset_pin(r->pin);
        }
        break;
    default:
        break;
    }
}

void devices_start(owl_node *n)
{
    uint64_t now = (uint64_t)(esp_timer_get_time() / 1000);
    memset(s_run, 0, sizeof s_run);
    for (int d = 0; d < n->wiring.count; d++) {
        run_t *r = &s_run[d];
        const owl_device *dev = &n->wiring.devices[d];
        if (n->driver[d] == NULL) {
            continue;                        // unknown_driver, said by owl_node
        }
        if (n->driver[d]->kind == OWL_CAT_DISPLAY) {
            r->kind = K_DISPLAY;             // screens.c's
            continue;
        }
        r->kind = kind_of(dev->driver);
        if (dev->place != 0 || r->kind == K_PARTNER) {
            say_state(n, d, "no_answer");    // a partner board's own devices: step 11
            set_bool(n, d, "online", false);
            r->kind = K_PARTNER;
            continue;
        }
        r->on = start_one(n, d, r, now);
        if (!r->on) {
            stop_one(r);
            say_state(n, d, "bad_pins");
            ESP_LOGW(TAG, "%s (%s): its pins do not suit it", dev->id, dev->driver);
        } else if (r->kind >= K_BUTTON) {
            say_state(n, d, "ok");           // inputs and outputs: running is all there is to it
        }
    }
}

void devices_stop(owl_node *n)
{
    for (int d = 0; d < n->wiring.count && d < OWL_MAX_DEVICES; d++) {
        if (s_run[d].on) {
            stop_one(&s_run[d]);
        }
    }
    memset(s_run, 0, sizeof s_run);
    i2c_bus_free_all();
}

/* -- every turn ------------------------------------------------------------------------------------------ */

#define CCS_WARM_MS (20 * 60 * 1000)        // the CCS811's first 20 minutes: its numbers still settle
#define CCS_TELL_MS 60000                    // it is told the air it counts in once a minute
#define CLIMATE_MS 120000                    // a temperature and humidity read longer ago are not told

/* a device of the wiring that reads both a temperature and a humidity, and read them lately */
static bool climate_of(owl_node *n, int k, uint64_t now)
{
    const run_t *o = &s_run[k];
    if (!o->on || o->good == 0 || now - o->good > CLIMATE_MS || (o->kind == K_BME280 && !o->cal.humidity)) {
        return false;
    }
    const owl_value *t = value_of(n, k, "temperature");
    const owl_value *h = value_of(n, k, "humidity");
    return t != NULL && h != NULL && t->type == OWL_FLOAT && h->type == OWL_FLOAT;
}

/* The CCS811 counts better told the air's temperature and humidity: those of a sensor on its own I2C bus
 * (it sits by it), else of any other on the controller. None at all: it counts in 25 C and 50 %. */
static void tell_climate(owl_node *n, int d, run_t *r, uint64_t now)
{
    int by = -1;
    for (int k = 0; k < n->wiring.count && k < OWL_MAX_DEVICES; k++) {
        if (k == d || !climate_of(n, k, now)) {
            continue;
        }
        if (s_run[k].bus == r->bus) {
            by = k;
            break;
        }
        if (by < 0) {
            by = k;
        }
    }
    if (by >= 0) {
        ccs_climate(r->bus, r->addr, value_of(n, by, "temperature")->v.f, value_of(n, by, "humidity")->v.f);
        r->told = now;
    }
}

static void read_now(owl_node *n, int d, run_t *r, uint64_t now)
{
    float a;
    float b;
    float c;
    r->next = now + r->every;
    switch (r->kind) {
    case K_DHT:
        if (dht_read(r->pin, r->model, &a, &b)) {
            set_float(n, d, "temperature", a);
            set_float(n, d, "humidity", b);
            reading(n, d, r, now, true);
        } else {
            reading(n, d, r, now, false);
        }
        break;
    case K_DS18B20:
        if (!r->asked) {
            r->asked = ds_start(r->pin);
            if (r->asked) {
                r->next = now + 800;         // its conversion: 750 ms
            } else {
                reading(n, d, r, now, false);
            }
        } else {
            r->asked = false;
            bool ok = ds_read(r->pin, &a);
            if (ok) {
                set_float(n, d, "temperature", a);
            }
            reading(n, d, r, now, ok);
            r->next = now + (r->every > 800 ? r->every - 800 : 200);
        }
        break;
    case K_BME280:
        if (!r->begun) {
            r->begun = bme_begin(r->bus, r->addr, &r->cal);
            if (r->begun) {
                r->next = now + 1000;        // its filter's first readings
            } else {
                reading(n, d, r, now, false);
            }
        } else if (bme_read(r->bus, r->addr, &r->cal, &a, &b, &c)) {
            set_float(n, d, "temperature", a);
            set_float(n, d, "pressure", b);
            if (r->cal.humidity) {
                set_float(n, d, "humidity", c);
            }
            reading(n, d, r, now, true);
        } else {
            reading(n, d, r, now, false);
        }
        break;
    case K_SHT3X:
        if (!r->asked) {
            r->asked = sht_start(r->bus, r->addr);
            if (r->asked) {
                r->next = now + 20;          // its measurement: 15 ms
            } else {
                reading(n, d, r, now, false);
            }
        } else {
            r->asked = false;
            bool ok = sht_read(r->bus, r->addr, &a, &b);
            if (ok) {
                set_float(n, d, "temperature", a);
                set_float(n, d, "humidity", b);
            }
            reading(n, d, r, now, ok);
            r->next = now + (r->every > 20 ? r->every - 20 : 20);
        }
        break;
    case K_BH1750:
        if (!r->begun) {
            r->begun = bh_begin(r->bus, r->addr);
            if (r->begun) {
                r->next = now + 200;         // its first measurement: 120 ms
            } else {
                reading(n, d, r, now, false);
            }
        } else if (bh_read(r->bus, r->addr, &a)) {
            set_float(n, d, "light", a);
            reading(n, d, r, now, true);
        } else {
            reading(n, d, r, now, false);
        }
        break;
    case K_CCS811: {
        if (!r->begun) {
            r->begun = ccs_begin(r->bus, r->addr);
            if (r->begun) {
                r->warm = now + CCS_WARM_MS;
                r->told = 0;
                r->waits = 0;
                r->next = now + 1100;        // its first result: a second on
            } else {
                reading(n, d, r, now, false);
            }
            break;
        }
        uint16_t co2 = 0;
        uint16_t voc = 0;
        int got = ccs_read(r->bus, r->addr, &co2, &voc);
        if (got == 0 && ++r->waits <= 10) {
            r->next = now + 300;             // no new result yet: asked again soon, for three seconds at most
            break;
        }
        r->waits = 0;
        if (got == 1) {
            set_int(n, d, "eco2", co2);
            set_int(n, d, "tvoc", voc);
        }
        reading(n, d, r, now, got == 1);
        if (got == 1 && now < r->warm) {
            say_state(n, d, "warming_up");
        }
        if (got == 1 && (r->told == 0 || now - r->told >= CCS_TELL_MS)) {
            tell_climate(n, d, r, now);
        }
        break;
    }
    case K_HDC1080:
        if (!r->begun) {
            r->begun = hdc_begin(r->bus, r->addr);
            if (!r->begun) {
                reading(n, d, r, now, false);
                break;
            }
        }
        if (!r->asked) {
            r->asked = hdc_start(r->bus, r->addr);
            if (r->asked) {
                r->next = now + 20;          // its measurement: 13 ms
            } else {
                reading(n, d, r, now, false);
            }
        } else {
            r->asked = false;
            bool ok = hdc_read(r->bus, r->addr, &a, &b);
            if (ok) {
                set_float(n, d, "temperature", a);
                set_float(n, d, "humidity", b);
            }
            reading(n, d, r, now, ok);
            r->next = now + (r->every > 20 ? r->every - 20 : 20);
        }
        break;
    case K_ADS1X15: {
        /* the whole conversion in one go: devices on other inputs of the same chip ask it one after another */
        bool ok = ads_read(r->bus, r->addr, r->channel, r->range, &a);
        if (ok) {
            set_float(n, d, "volts", a);
        }
        reading(n, d, r, now, ok);
        break;
    }
    case K_ANALOG: {
        int raw = 0;
        bool ok = adc_oneshot_read(s_adc1, r->adc, &raw) == ESP_OK;
        if (ok) {
            set_int(n, d, "raw", raw);
            int mv = 0;
            if (r->cali != NULL && adc_cali_raw_to_voltage(r->cali, raw, &mv) == ESP_OK) {
                set_float(n, d, "volts", (float)mv / 1000.0f);
            }
        }
        reading(n, d, r, now, ok);
        break;
    }
    default:
        break;
    }
}

/* a button or a PIR: a level 30 ms unchanged is taken */
static void watch_input(owl_node *n, int d, run_t *r, uint64_t now)
{
    int level = gpio_get_level(r->pin);
    if (level != r->level) {
        r->level = level;
        r->moved = now;
        return;
    }
    if (level == r->stable || now - r->moved < 30) {
        return;
    }
    r->stable = level;
    if (r->kind == K_BUTTON) {
        bool pressed = (level == 0) == r->invert;
        set_bool(n, d, "pressed", pressed);
        if (pressed) {
            set_int(n, d, "presses", ++r->presses);
        }
    } else {
        set_bool(n, d, "motion", level == 1);
    }
}

int32_t devices_age(int device, uint64_t now)
{
    if (device < 0 || device >= OWL_MAX_DEVICES || !s_run[device].on) {
        return -1;
    }
    const run_t *r = &s_run[device];
    if (r->kind < K_DHT || r->kind > K_ANALOG) {
        return 0;                            // an input or an actuator: what it says is what it is now
    }
    return r->good == 0 ? -1 : (int32_t)((now - r->good) / 1000);
}

void devices_tick(owl_node *n, uint64_t now, bool online)
{
    if (s_online && !online) {
        s_losing = true;                     // the server was there and is not now: it has a minute to come back
        s_lost_at = now;
    } else if (online) {
        s_losing = false;
    }
    s_online = online;
    bool gone = s_losing && now - s_lost_at >= SERVER_GONE_MS;
    if (gone) {
        s_losing = false;                    // once: the relays go safe, and a wish switches them again
    }
    for (int d = 0; d < n->wiring.count; d++) {
        run_t *r = &s_run[d];
        if (!r->on) {
            continue;
        }
        switch (r->kind) {
        case K_BUTTON:
        case K_MOTION:
            watch_input(n, d, r, now);
            break;
        case K_RELAY:
            if (gone) {
                relay_set(n, d, r, r->safe); // "at start and when the server is gone"
            }
            break;
        case K_BUZZER:
            if (r->beep_until != 0 && now >= r->beep_until) {
                r->beep_until = 0;
                pwm_duty(r->pwm, 0);
                set_int(n, d, "beep", 0);
            }
            break;
        default:
            if (now >= r->next) {
                read_now(n, d, r, now);
            }
            break;
        }
    }
}

void devices_wish(owl_node *n, int value)
{
    const owl_value *v = &n->values.items[value];
    int d = v->owner;
    run_t *r = &s_run[d];
    if (d >= n->wiring.count) {
        return;
    }
    if (r->kind == K_DISPLAY) {
        if (strcmp(v->name, "brightness") == 0) {
            screens_brightness(d, v->v.i);
        }
        return;
    }
    if (!r->on) {
        return;
    }
    uint64_t now = (uint64_t)(esp_timer_get_time() / 1000);
    switch (r->kind) {
    case K_RELAY:
        relay_set(n, d, r, v->v.b);
        break;
    case K_LED: {
        int pct = v->v.i < 0 ? 0 : (v->v.i > 100 ? 100 : v->v.i);
        pwm_duty(r->pwm, full(r) * (uint32_t)pct / 100);
        break;
    }
    case K_WS2812:
        ws_show(n, d, r);
        break;
    case K_BUZZER:
        if (v->v.i > 0) {
            int ms = v->v.i > 10000 ? 10000 : v->v.i;
            pwm_duty(r->pwm, full(r) / 2);
            r->beep_until = now + (uint64_t)ms;
        } else {
            pwm_duty(r->pwm, 0);
            r->beep_until = 0;
        }
        break;
    case K_SERVO:
        pwm_duty(r->pwm, servo_duty(v->v.i));
        break;
    default:
        break;
    }
}
