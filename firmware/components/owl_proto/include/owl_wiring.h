// The wiring's bytes (docs/PROTOCOL.md 6): the controller's devices, each a
// driver on certain pins with its options, as the server sends them and the
// controller keeps them in its flash.
#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#define OWL_WIRING_VERSION 1
#define OWL_MAX_DEVICES 32
#define OWL_MAX_PINS 8
#define OWL_MAX_OPTIONS 12
#define OWL_DEVICE_ID_MAX 32    // as the server checks it: [a-z][a-z0-9_]{0,31}
#define OWL_DRIVER_MAX 15
#define OWL_ROLE_MAX 7
#define OWL_KEY_MAX 11
/** The largest wiring a controller takes: 32 devices of 8 pins and 12 options fit in it. */
#define OWL_WIRING_MAX 12288

typedef struct {
    char role[OWL_ROLE_MAX + 1];
    uint8_t gpio;
} owl_pin;

typedef struct {
    char key[OWL_KEY_MAX + 1];
    int32_t value;
} owl_option;

typedef struct {
    char id[OWL_DEVICE_ID_MAX + 1];
    char driver[OWL_DRIVER_MAX + 1];
    uint8_t place;                      // 0 the controller's own pins, 1 its partner's
    uint8_t pin_count;
    owl_pin pins[OWL_MAX_PINS];
    uint8_t option_count;
    owl_option options[OWL_MAX_OPTIONS];
} owl_device;

typedef struct {
    uint8_t count;
    owl_device devices[OWL_MAX_DEVICES];
} owl_wiring;

/** The wiring's bytes read whole; false when they do not read (nothing is kept then). */
bool owl_wiring_decode(const uint8_t *bytes, size_t len, owl_wiring *out);

/** The GPIO of a pin's role; -1 when the device has no such pin. */
int owl_device_pin(const owl_device *d, const char *role);

/** An option's value, or fallback when the wiring does not say it. */
int32_t owl_device_option(const owl_device *d, const char *key, int32_t fallback);
