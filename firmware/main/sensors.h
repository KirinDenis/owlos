// The sensors' own talk, each to its datasheet: DHT11/22 and DS18B20 on one wire of their own, BME280 (or
// BMP280), SHT3x and BH1750 on I2C. A read that does not come right says false; devices.c keeps the state.
#pragma once

#include <stdbool.h>
#include <stdint.h>

#include "i2c_bus.h"

/* DHT11 and DHT22 (AM2302): the pin open drain, pulled up; model 11 or 22 */
void dht_pin(int pin);
bool dht_read(int pin, int model, float *celsius, float *humidity);

/* DS18B20: one probe on its pin, 4.7k to 3V3; a conversion takes 750 ms, so start, then read a second on */
void ds_pin(int pin);
bool ds_start(int pin);
bool ds_read(int pin, float *celsius);

/* BME280, or a BMP280 (no humidity): its trimming, read once at the start */
typedef struct {
    uint16_t t1;
    int16_t t2, t3;
    uint16_t p1;
    int16_t p2, p3, p4, p5, p6, p7, p8, p9;
    uint8_t h1;
    int16_t h2;
    uint8_t h3;
    int16_t h4, h5;
    int8_t h6;
    bool humidity;                           // a BME280: it has a humidity sensor
} bme_cal;
bool bme_begin(i2c_bus *b, uint8_t addr, bme_cal *c);
bool bme_read(i2c_bus *b, uint8_t addr, const bme_cal *c, float *celsius, float *hpa, float *humidity);

/* SHT3x: a measurement is asked for, then read 15 ms or more after */
bool sht_start(i2c_bus *b, uint8_t addr);
bool sht_read(i2c_bus *b, uint8_t addr, float *celsius, float *humidity);

/* BH1750: measures on its own once started */
bool bh_begin(i2c_bus *b, uint8_t addr);
bool bh_read(i2c_bus *b, uint8_t addr, float *lux);
