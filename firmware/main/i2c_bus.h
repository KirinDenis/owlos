// I2C by hand on any two pins the wiring names (the skills' esp32-runtime i2c_bus.c, its pins made a
// bus's own): IDF 5.5's i2c_master can spin for ever after a NACK on the classic ESP32, this cannot. About
// 90 kHz; a slave may stretch the clock up to 25 ms. Devices on the same two pins share one bus.
#pragma once

#include <stdbool.h>
#include <stdint.h>

typedef struct {
    int sda;
    int scl;
    bool up;                                 // its pins are set up
    bool err;                                // the last transfer ran out of time
} i2c_bus;

/** The bus on these pins, made on first use (up to 4 buses); NULL when there is no room. */
i2c_bus *i2c_bus_on(int sda, int scl);

/** Every bus let go, its pins back to plain inputs: before a new wiring. */
void i2c_bus_free_all(void);

/** A write, a repeated start, a read; either may be empty. true: every byte acked. */
bool i2c_txrx(i2c_bus *b, uint8_t addr, const uint8_t *w, int nw, uint8_t *r, int nr);

/** One byte (a register or a control byte), then n more, in one transfer. */
bool i2c_write(i2c_bus *b, uint8_t addr, uint8_t first, const uint8_t *data, int n);

bool i2c_probe(i2c_bus *b, uint8_t addr);
bool i2c_rd(i2c_bus *b, uint8_t addr, uint8_t reg, uint8_t *buf, int n);
bool i2c_wr(i2c_bus *b, uint8_t addr, uint8_t reg, uint8_t value);
