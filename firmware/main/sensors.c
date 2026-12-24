// The sensors' own talk. DHT and DS18B20 are timed by hand (the skills' esp32-data-sources: dht22.md was
// measured on the Air Quality board, ds18b20.md built to Maxim's AN126); BME280, SHT3x, BH1750, CCS811,
// HDC1080 and ADS1x15 follow their datasheets over i2c_bus.c. Only the bits' timing runs with interrupts off,
// never a wait.
#include "sensors.h"

#include <math.h>
#include <string.h>

#include "driver/gpio.h"
#include "esp_cpu.h"
#include "esp_rom_sys.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "sdkconfig.h"

#define MHZ CONFIG_ESP_DEFAULT_CPU_FREQ_MHZ

static portMUX_TYPE s_mux = portMUX_INITIALIZER_UNLOCKED;

static void open_drain(int pin)
{
    gpio_reset_pin(pin);
    gpio_set_direction(pin, GPIO_MODE_INPUT_OUTPUT_OD);
    gpio_set_pull_mode(pin, GPIO_PULLUP_ONLY);
    gpio_set_level(pin, 1);
}

/* -- DHT11, DHT22 --------------------------------------------------------------------------------------- */

void dht_pin(int pin)
{
    open_drain(pin);
}

/* how long the line stays at level, in us; -1 after max_us */
static int hold(int pin, int level, int max_us)
{
    uint32_t t0 = esp_cpu_get_cycle_count();
    uint32_t limit = (uint32_t)max_us * MHZ;
    while (gpio_get_level(pin) == level) {
        if (esp_cpu_get_cycle_count() - t0 > limit) {
            return -1;
        }
    }
    return (int)((esp_cpu_get_cycle_count() - t0) / MHZ);
}

bool dht_read(int pin, int model, float *celsius, float *humidity)
{
    uint8_t b[5] = { 0 };
    bool ok = true;
    gpio_set_level(pin, 0);                  // start: low, 1 ms for a DHT22, 18 ms or more for a DHT11
    if (model == 11) {
        vTaskDelay(pdMS_TO_TICKS(20));
    } else {
        esp_rom_delay_us(1200);
    }
    portENTER_CRITICAL(&s_mux);
    gpio_set_level(pin, 1);                  // let go: the pull-up lifts the line
    if (hold(pin, 1, 100) < 0 || hold(pin, 0, 100) < 0 || hold(pin, 1, 100) < 0) {
        ok = false;                          // its answer: low 80 us, high 80 us
    }
    for (int i = 0; ok && i < 40; i++) {
        int high;
        if (hold(pin, 0, 80) < 0 || (high = hold(pin, 1, 100)) < 0) {
            ok = false;
            break;
        }
        b[i >> 3] = (uint8_t)(b[i >> 3] << 1 | (high > 45));   // 26-28 us a 0, 70 us a 1
    }
    portEXIT_CRITICAL(&s_mux);
    if (!ok || (uint8_t)(b[0] + b[1] + b[2] + b[3]) != b[4]) {
        return false;
    }
    float h;
    float t;
    if (model == 11) {
        h = (float)b[0] + (float)b[1] * 0.1f;
        t = (float)b[2] + (float)(b[3] & 0x7F) * 0.1f;
        if (b[3] & 0x80) {
            t = -t;
        }
    } else {
        h = (float)((b[0] << 8) | b[1]) * 0.1f;
        t = (float)(((b[2] & 0x7F) << 8) | b[3]) * 0.1f;
        if (b[2] & 0x80) {
            t = -t;
        }
    }
    if (h < 0.0f || h > 100.0f || t < -40.0f || t > 80.0f) {
        return false;
    }
    *celsius = t;
    *humidity = h;
    return true;
}

/* -- DS18B20 -------------------------------------------------------------------------------------------- */

void ds_pin(int pin)
{
    open_drain(pin);
}

static bool ow_reset(int pin)
{
    if (!gpio_get_level(pin)) {              // held low: shorted, or nothing pulls it up
        esp_rom_delay_us(10);
        if (!gpio_get_level(pin)) {
            return false;
        }
    }
    gpio_set_level(pin, 0);
    esp_rom_delay_us(480);
    portENTER_CRITICAL(&s_mux);
    gpio_set_level(pin, 1);
    esp_rom_delay_us(70);
    bool present = !gpio_get_level(pin);     // the probe answers by pulling the line low
    portEXIT_CRITICAL(&s_mux);
    esp_rom_delay_us(410);
    return present;
}

static void ow_write_bit(int pin, int bit)
{
    portENTER_CRITICAL(&s_mux);
    gpio_set_level(pin, 0);
    esp_rom_delay_us(bit ? 6 : 60);
    gpio_set_level(pin, 1);
    portEXIT_CRITICAL(&s_mux);
    esp_rom_delay_us(bit ? 64 : 10);
}

static int ow_read_bit(int pin)
{
    portENTER_CRITICAL(&s_mux);
    gpio_set_level(pin, 0);
    esp_rom_delay_us(3);
    gpio_set_level(pin, 1);
    esp_rom_delay_us(10);
    int bit = gpio_get_level(pin);
    portEXIT_CRITICAL(&s_mux);
    esp_rom_delay_us(53);
    return bit;
}

static void ow_write(int pin, uint8_t v)
{
    for (int i = 0; i < 8; i++) {
        ow_write_bit(pin, (v >> i) & 1);     // least significant bit first
    }
}

static uint8_t ow_read(int pin)
{
    uint8_t v = 0;
    for (int i = 0; i < 8; i++) {
        v |= (uint8_t)(ow_read_bit(pin) << i);
    }
    return v;
}

/* Dallas CRC-8: x^8 + x^5 + x^4 + 1, reflected (0x8C), from 0 */
static uint8_t crc8_dallas(const uint8_t *b, int n)
{
    uint8_t crc = 0;
    for (int i = 0; i < n; i++) {
        uint8_t v = b[i];
        for (int k = 0; k < 8; k++) {
            uint8_t mix = (crc ^ v) & 1;
            crc >>= 1;
            if (mix) {
                crc ^= 0x8C;
            }
            v >>= 1;
        }
    }
    return crc;
}

bool ds_start(int pin)
{
    if (!ow_reset(pin)) {
        return false;
    }
    ow_write(pin, 0xCC);                     // SKIP ROM: the one probe on this pin
    ow_write(pin, 0x44);                     // CONVERT T
    return true;
}

bool ds_read(int pin, float *celsius)
{
    if (!ow_reset(pin)) {
        return false;
    }
    ow_write(pin, 0xCC);
    ow_write(pin, 0xBE);                     // READ SCRATCHPAD
    uint8_t b[9];
    bool zeros = true;
    bool ones = true;
    for (int i = 0; i < 9; i++) {
        b[i] = ow_read(pin);
        zeros = zeros && b[i] == 0x00;
        ones = ones && b[i] == 0xFF;
    }
    if (zeros || ones || crc8_dallas(b, 8) != b[8]) {
        return false;                        // all zeros pass the CRC: a line stuck low
    }
    float t = (float)(int16_t)((b[1] << 8) | b[0]) / 16.0f;
    if (t < -56.0f || t > 126.0f) {
        return false;
    }
    *celsius = t;
    return true;
}

/* -- BME280, BMP280 (Bosch's datasheet, its compensation in whole numbers) ------------------------------- */

static int16_t s16(const uint8_t *p)
{
    return (int16_t)(p[0] | (p[1] << 8));
}

bool bme_begin(i2c_bus *b, uint8_t addr, bme_cal *c)
{
    uint8_t id;
    if (!i2c_rd(b, addr, 0xD0, &id, 1) || (id != 0x60 && id != 0x58)) {
        return false;                        // 0x60 a BME280, 0x58 a BMP280
    }
    memset(c, 0, sizeof *c);
    c->humidity = id == 0x60;
    i2c_wr(b, addr, 0xE0, 0xB6);             // a soft reset: its registers as at power on
    vTaskDelay(pdMS_TO_TICKS(10));
    uint8_t t[24];
    if (!i2c_rd(b, addr, 0x88, t, 24)) {
        return false;
    }
    c->t1 = (uint16_t)(t[0] | (t[1] << 8));
    c->t2 = s16(t + 2);
    c->t3 = s16(t + 4);
    c->p1 = (uint16_t)(t[6] | (t[7] << 8));
    c->p2 = s16(t + 8);
    c->p3 = s16(t + 10);
    c->p4 = s16(t + 12);
    c->p5 = s16(t + 14);
    c->p6 = s16(t + 16);
    c->p7 = s16(t + 18);
    c->p8 = s16(t + 20);
    c->p9 = s16(t + 22);
    if (c->humidity) {
        uint8_t h1;
        uint8_t h[7];
        if (!i2c_rd(b, addr, 0xA1, &h1, 1) || !i2c_rd(b, addr, 0xE1, h, 7)) {
            return false;
        }
        c->h1 = h1;
        c->h2 = s16(h);
        c->h3 = h[2];
        c->h4 = (int16_t)((int8_t)h[3] * 16 + (h[4] & 0x0F));
        c->h5 = (int16_t)((int8_t)h[5] * 16 + (h[4] >> 4));
        c->h6 = (int8_t)h[6];
        i2c_wr(b, addr, 0xF2, 0x01);         // humidity x1: before ctrl_meas, which makes it count
    }
    return i2c_wr(b, addr, 0xF5, 0x90) &&    // a reading every 500 ms, the IIR filter at 16
           i2c_wr(b, addr, 0xF4, 0x57);      // temperature x2, pressure x16, measuring on its own
}

bool bme_read(i2c_bus *b, uint8_t addr, const bme_cal *c, float *celsius, float *hpa, float *humidity)
{
    uint8_t d[8];
    if (!i2c_rd(b, addr, 0xF7, d, c->humidity ? 8 : 6)) {
        return false;
    }
    int32_t adc_p = (d[0] << 12) | (d[1] << 4) | (d[2] >> 4);
    int32_t adc_t = (d[3] << 12) | (d[4] << 4) | (d[5] >> 4);
    if (adc_t == 0x80000 || adc_p == 0x80000) {
        return false;                        // nothing measured yet
    }
    int32_t v1 = ((((adc_t >> 3) - ((int32_t)c->t1 << 1))) * (int32_t)c->t2) >> 11;
    int32_t v2 = (((((adc_t >> 4) - (int32_t)c->t1) * ((adc_t >> 4) - (int32_t)c->t1)) >> 12) * (int32_t)c->t3) >> 14;
    int32_t t_fine = v1 + v2;
    *celsius = (float)((t_fine * 5 + 128) >> 8) / 100.0f;

    int64_t a = (int64_t)t_fine - 128000;
    int64_t e = a * a * (int64_t)c->p6;
    e = e + ((a * (int64_t)c->p5) * 131072);
    e = e + ((int64_t)c->p4 * 34359738368LL);
    a = ((a * a * (int64_t)c->p3) / 256) + ((a * (int64_t)c->p2) * 4096);
    a = ((140737488355328LL + a) * (int64_t)c->p1) / 8589934592LL;
    if (a == 0) {
        return false;                        // never a divide by zero
    }
    int64_t p = 1048576 - adc_p;
    p = (((p * 2147483648LL) - e) * 3125) / a;
    a = ((int64_t)c->p9 * (p / 8192) * (p / 8192)) / 33554432;
    e = ((int64_t)c->p8 * p) / 524288;
    p = ((p + a + e) / 256) + ((int64_t)c->p7 * 16);
    *hpa = (float)p / 256.0f / 100.0f;       // Pa in Q24.8, to hPa

    *humidity = NAN;
    if (c->humidity) {
        int32_t adc_h = (d[6] << 8) | d[7];
        int32_t h = t_fine - 76800;
        h = (((((adc_h << 14) - ((int32_t)c->h4 << 20) - ((int32_t)c->h5 * h)) + 16384) >> 15) *
             (((((((h * (int32_t)c->h6) >> 10) * (((h * (int32_t)c->h3) >> 11) + 32768)) >> 10) + 2097152) * (int32_t)c->h2 + 8192) >> 14));
        h = h - (((((h >> 15) * (h >> 15)) >> 7) * (int32_t)c->h1) >> 4);
        h = h < 0 ? 0 : h;
        h = h > 419430400 ? 419430400 : h;
        *humidity = (float)(h >> 12) / 1024.0f;
    }
    return *hpa > 300.0f && *hpa < 1100.0f;
}

/* -- SHT3x ---------------------------------------------------------------------------------------------- */

/* Sensirion's CRC-8: 0x31, from 0xFF */
static uint8_t crc8_sensirion(const uint8_t *b, int n)
{
    uint8_t crc = 0xFF;
    for (int i = 0; i < n; i++) {
        crc ^= b[i];
        for (int k = 0; k < 8; k++) {
            crc = (crc & 0x80) ? (uint8_t)((crc << 1) ^ 0x31) : (uint8_t)(crc << 1);
        }
    }
    return crc;
}

bool sht_start(i2c_bus *b, uint8_t addr)
{
    const uint8_t once[2] = { 0x24, 0x00 };  // one measurement, high repeatability, the clock never held
    return i2c_txrx(b, addr, once, 2, NULL, 0);
}

bool sht_read(i2c_bus *b, uint8_t addr, float *celsius, float *humidity)
{
    uint8_t d[6];
    if (!i2c_txrx(b, addr, NULL, 0, d, 6) || crc8_sensirion(d, 2) != d[2] || crc8_sensirion(d + 3, 2) != d[5]) {
        return false;
    }
    *celsius = -45.0f + 175.0f * (float)((d[0] << 8) | d[1]) / 65535.0f;
    *humidity = 100.0f * (float)((d[3] << 8) | d[4]) / 65535.0f;
    return true;
}

/* -- BH1750 --------------------------------------------------------------------------------------------- */

bool bh_begin(i2c_bus *b, uint8_t addr)
{
    const uint8_t on = 0x01;                 // power on
    const uint8_t go = 0x10;                 // measuring on its own, 1 lx steps, every 120 ms
    return i2c_txrx(b, addr, &on, 1, NULL, 0) && i2c_txrx(b, addr, &go, 1, NULL, 0);
}

bool bh_read(i2c_bus *b, uint8_t addr, float *lux)
{
    uint8_t d[2];
    if (!i2c_txrx(b, addr, NULL, 0, d, 2)) {
        return false;
    }
    *lux = (float)((d[0] << 8) | d[1]) / 1.2f;
    return true;
}

/* -- CCS811 (ams's datasheet; the order of its start and STATUS read first were measured on the Air Quality
 * board: the status byte inside the result never showed a new one there) ------------------------------------ */

bool ccs_begin(i2c_bus *b, uint8_t addr)
{
    static const uint8_t reset[4] = { 0x11, 0xE5, 0x72, 0x8A };
    if (!i2c_write(b, addr, 0xFF, reset, 4)) {
        return false;                        // a soft reset, back to its boot mode: nothing answered it
    }
    vTaskDelay(pdMS_TO_TICKS(100));
    uint8_t id = 0;
    uint8_t status = 0;
    if (!i2c_rd(b, addr, 0x20, &id, 1) || id != 0x81) {
        return false;                        // HW_ID: 0x81 is a CCS811
    }
    if (!i2c_rd(b, addr, 0x00, &status, 1) || (status & 0x10) == 0) {
        return false;                        // APP_VALID: it has its app
    }
    const uint8_t app_start = 0xF4;          // APP_START: its address alone, no data
    if (!i2c_txrx(b, addr, &app_start, 1, NULL, 0)) {
        return false;
    }
    vTaskDelay(pdMS_TO_TICKS(100));
    if (!i2c_rd(b, addr, 0x00, &status, 1) || (status & 0x80) == 0) {
        return false;                        // FW_MODE: the app runs
    }
    return i2c_wr(b, addr, 0x01, 0x10);      // MEAS_MODE: drive mode 1, a result every second
}

int ccs_read(i2c_bus *b, uint8_t addr, uint16_t *eco2, uint16_t *tvoc)
{
    uint8_t status = 0;
    if (!i2c_rd(b, addr, 0x00, &status, 1)) {
        return -1;
    }
    if ((status & 0x01) != 0) {
        uint8_t why = 0;
        i2c_rd(b, addr, 0xE0, &why, 1);      // reading ERROR_ID clears it
        return -1;
    }
    if ((status & 0x08) == 0) {
        return 0;                            // DATA_READY: nothing new since the last read
    }
    uint8_t d[4];
    if (!i2c_rd(b, addr, 0x02, d, 4)) {      // ALG_RESULT_DATA: eCO2, then TVOC
        return -1;
    }
    *eco2 = (uint16_t)((d[0] << 8) | d[1]);
    *tvoc = (uint16_t)((d[2] << 8) | d[3]);
    return 1;
}

bool ccs_climate(i2c_bus *b, uint8_t addr, float celsius, float humidity)
{
    if (!isfinite(celsius) || !isfinite(humidity) || humidity < 0.0f || humidity > 100.0f || celsius < -25.0f || celsius > 100.0f) {
        return false;
    }
    /* ENV_DATA: the humidity, then the temperature counted from -25 C, each in 1/512 */
    uint16_t h = (uint16_t)lrintf(humidity * 512.0f);
    uint16_t t = (uint16_t)lrintf((celsius + 25.0f) * 512.0f);
    const uint8_t env[4] = { (uint8_t)(h >> 8), (uint8_t)h, (uint8_t)(t >> 8), (uint8_t)t };
    return i2c_write(b, addr, 0x05, env, 4);
}

/* -- HDC1080 (TI's datasheet; on the Air Quality board where its README says SI7021) ------------------------ */

bool hdc_begin(i2c_bus *b, uint8_t addr)
{
    uint8_t maker[2] = { 0 };
    uint8_t device[2] = { 0 };
    if (!i2c_rd(b, addr, 0xFE, maker, 2) || !i2c_rd(b, addr, 0xFF, device, 2)) {
        return false;
    }
    if (maker[0] != 0x54 || maker[1] != 0x49 || device[0] != 0x10 || device[1] != 0x50) {
        return false;                        // TI's 0x5449, the HDC1080's 0x1050
    }
    const uint8_t both[2] = { 0x10, 0x00 };  // the heater off, temperature and humidity together, 14 bit each
    return i2c_write(b, addr, 0x02, both, 2);
}

bool hdc_start(i2c_bus *b, uint8_t addr)
{
    const uint8_t go = 0x00;                 // the pointer to the temperature: a measurement starts
    return i2c_txrx(b, addr, &go, 1, NULL, 0);
}

bool hdc_read(i2c_bus *b, uint8_t addr, float *celsius, float *humidity)
{
    uint8_t d[4];
    if (!i2c_txrx(b, addr, NULL, 0, d, 4)) {
        return false;                        // a plain read: it says no while it still measures (13 ms)
    }
    *celsius = (float)((d[0] << 8) | d[1]) * (165.0f / 65536.0f) - 40.0f;
    *humidity = (float)((d[2] << 8) | d[3]) * (100.0f / 65536.0f);
    return true;
}

/* -- ADS1015, ADS1115 (TI's datasheets: the ADS1015 keeps its 12 bits at the top of the same 16) ------------- */

bool ads_read(i2c_bus *b, uint8_t addr, int channel, int range, float *volts)
{
    static const float FULL[6] = { 6.144f, 4.096f, 2.048f, 1.024f, 0.512f, 0.256f };
    if (channel < 0 || channel > 3 || range < 0 || range > 5) {
        return false;
    }
    /* OS: one conversion; MUX: this input against ground; PGA; single shot; 128 a second on the ADS1115
     * (1600 on the ADS1015); the comparator off */
    uint16_t config = (uint16_t)(0x8000 | ((4 + channel) << 12) | (range << 9) | 0x0100 | 0x0080 | 0x0003);
    const uint8_t c[2] = { (uint8_t)(config >> 8), (uint8_t)config };
    if (!i2c_write(b, addr, 0x01, c, 2)) {
        return false;
    }
    uint8_t d[2] = { 0 };
    for (int i = 0; i < 8; i++) {            // 8 ms at 128 a second
        vTaskDelay(pdMS_TO_TICKS(2));
        if (!i2c_rd(b, addr, 0x01, d, 2)) {
            return false;
        }
        if ((d[0] & 0x80) != 0) {
            break;                           // OS again: the conversion is done
        }
    }
    if ((d[0] & 0x80) == 0 || !i2c_rd(b, addr, 0x00, d, 2)) {
        return false;
    }
    *volts = (float)(int16_t)((d[0] << 8) | d[1]) * (FULL[range] / 32768.0f);
    return true;
}
