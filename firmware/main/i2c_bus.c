// I2C by hand (the skills' esp32-runtime references/code/i2c_bus.c, measured on the Air Quality board):
// both lines open drain with the pins' pull-ups on. SCL is let go and then waited for, as a slave may hold it
// while it thinks; an interrupt in the middle only makes a clock longer - the master owns the clock.
#include "i2c_bus.h"

#include <string.h>

#include "driver/gpio.h"
#include "esp_rom_sys.h"
#include "esp_timer.h"

#define HALF_US 5                            // half a clock: about 90 kHz
#define STRETCH_US 25000                     // the longest a slave may hold SCL
#define BUSES 4

static i2c_bus s_bus[BUSES];
static int s_count;

static inline void sda(i2c_bus *b, int v)
{
    gpio_set_level(b->sda, v);               // 1 = let go, the pull-up lifts it
}

static inline void scl(i2c_bus *b, int v)
{
    gpio_set_level(b->scl, v);
}

static inline int sda_in(i2c_bus *b)
{
    return gpio_get_level(b->sda);
}

static inline void half(void)
{
    esp_rom_delay_us(HALF_US);
}

/* let SCL go and wait till it really is high */
static bool scl_up(i2c_bus *b)
{
    scl(b, 1);
    if (gpio_get_level(b->scl)) {
        return true;
    }
    int64_t t0 = esp_timer_get_time();
    while (!gpio_get_level(b->scl)) {
        if (esp_timer_get_time() - t0 > STRETCH_US) {
            b->err = true;
            return false;
        }
    }
    return true;
}

static void start(i2c_bus *b)                // also the repeated start: SDA falls while SCL is high
{
    sda(b, 1);
    half();
    scl_up(b);
    half();
    sda(b, 0);
    half();
    scl(b, 0);
}

static void stop(i2c_bus *b)
{
    sda(b, 0);
    half();
    scl_up(b);
    half();
    sda(b, 1);
    half();
}

static bool put(i2c_bus *b, uint8_t v)       // true: the slave acked
{
    for (int i = 7; i >= 0; i--) {
        sda(b, (v >> i) & 1);
        half();
        if (!scl_up(b)) {
            return false;
        }
        half();
        scl(b, 0);
    }
    sda(b, 1);                               // let go for the ack
    half();
    if (!scl_up(b)) {
        return false;
    }
    bool ack = !sda_in(b);
    half();
    scl(b, 0);
    return ack;
}

static uint8_t get(i2c_bus *b, bool more)    // more: another byte is wanted, so this one is acked
{
    uint8_t v = 0;
    sda(b, 1);
    for (int i = 0; i < 8; i++) {
        half();
        if (!scl_up(b)) {
            return 0;
        }
        v = (uint8_t)(v << 1 | sda_in(b));
        half();
        scl(b, 0);
    }
    sda(b, more ? 0 : 1);
    half();
    scl_up(b);
    half();
    scl(b, 0);
    sda(b, 1);
    return v;
}

/* nine clocks while a slave holds SDA, then a stop */
static void recover(i2c_bus *b)
{
    sda(b, 1);
    for (int i = 0; i < 9 && !sda_in(b); i++) {
        scl(b, 0);
        half();
        scl_up(b);
        half();
    }
    stop(b);
}

static void bus_up(i2c_bus *b)
{
    if (b->up) {
        return;
    }
    gpio_config_t c = {
        .pin_bit_mask = (1ULL << b->sda) | (1ULL << b->scl),
        .mode = GPIO_MODE_INPUT_OUTPUT_OD,
        .pull_up_en = GPIO_PULLUP_ENABLE,
    };
    gpio_config(&c);
    sda(b, 1);
    scl(b, 1);
    b->up = true;
    recover(b);                              // a slave cut off mid byte by the last reset may still hold SDA
}

i2c_bus *i2c_bus_on(int sda_pin, int scl_pin)
{
    for (int i = 0; i < s_count; i++) {
        if (s_bus[i].sda == sda_pin && s_bus[i].scl == scl_pin) {
            return &s_bus[i];
        }
    }
    if (s_count == BUSES || !GPIO_IS_VALID_OUTPUT_GPIO(sda_pin) || !GPIO_IS_VALID_OUTPUT_GPIO(scl_pin) || sda_pin == scl_pin) {
        return NULL;
    }
    i2c_bus *b = &s_bus[s_count++];
    memset(b, 0, sizeof *b);
    b->sda = sda_pin;
    b->scl = scl_pin;
    return b;
}

void i2c_bus_free_all(void)
{
    for (int i = 0; i < s_count; i++) {
        if (s_bus[i].up) {
            gpio_reset_pin(s_bus[i].sda);
            gpio_reset_pin(s_bus[i].scl);
        }
    }
    memset(s_bus, 0, sizeof s_bus);
    s_count = 0;
}

bool i2c_txrx(i2c_bus *b, uint8_t addr, const uint8_t *w, int nw, uint8_t *r, int nr)
{
    if (b == NULL || addr == 0) {
        return false;
    }
    bus_up(b);
    b->err = false;
    bool ok = true;
    if (nw > 0 || nr == 0) {
        start(b);
        ok = put(b, (uint8_t)(addr << 1));
        for (int i = 0; ok && i < nw; i++) {
            ok = put(b, w[i]);
        }
    }
    if (ok && nr > 0) {
        start(b);
        ok = put(b, (uint8_t)(addr << 1 | 1));
        for (int i = 0; ok && i < nr; i++) {
            r[i] = get(b, i < nr - 1);
        }
    }
    stop(b);
    if (b->err || !sda_in(b)) {
        recover(b);                          // somebody still holds a line
    }
    return ok && !b->err;
}

bool i2c_write(i2c_bus *b, uint8_t addr, uint8_t first, const uint8_t *data, int n)
{
    if (b == NULL || addr == 0) {
        return false;
    }
    bus_up(b);
    b->err = false;
    start(b);
    bool ok = put(b, (uint8_t)(addr << 1)) && put(b, first);
    for (int i = 0; ok && i < n; i++) {
        ok = put(b, data[i]);
    }
    stop(b);
    if (b->err || !sda_in(b)) {
        recover(b);
    }
    return ok && !b->err;
}

bool i2c_probe(i2c_bus *b, uint8_t addr)
{
    return i2c_txrx(b, addr, NULL, 0, NULL, 0);
}

bool i2c_rd(i2c_bus *b, uint8_t addr, uint8_t reg, uint8_t *buf, int n)
{
    return i2c_txrx(b, addr, &reg, 1, buf, n);
}

bool i2c_wr(i2c_bus *b, uint8_t addr, uint8_t reg, uint8_t value)
{
    return i2c_write(b, addr, reg, &value, 1);
}
