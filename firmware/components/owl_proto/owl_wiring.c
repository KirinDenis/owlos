#include "owl_wiring.h"

#include <string.h>

#include "owl_wire.h"

bool owl_wiring_decode(const uint8_t *bytes, size_t len, owl_wiring *out)
{
    owl_r r;
    owl_r_init(&r, bytes, len);
    memset(out, 0, sizeof *out);
    if (owl_r_u8(&r) != OWL_WIRING_VERSION) {
        return false;
    }
    uint8_t count = owl_r_u8(&r);
    if (count > OWL_MAX_DEVICES) {
        return false;
    }
    for (uint8_t i = 0; i < count && !r.bad; i++) {
        owl_device *d = &out->devices[i];
        owl_r_str8(&r, d->id, sizeof d->id);
        owl_r_str8(&r, d->driver, sizeof d->driver);
        d->place = owl_r_u8(&r);
        d->pin_count = owl_r_u8(&r);
        if (d->pin_count > OWL_MAX_PINS || d->id[0] == 0) {
            return false;
        }
        for (uint8_t p = 0; p < d->pin_count; p++) {
            owl_r_str8(&r, d->pins[p].role, sizeof d->pins[p].role);
            d->pins[p].gpio = owl_r_u8(&r);
        }
        d->option_count = owl_r_u8(&r);
        if (d->option_count > OWL_MAX_OPTIONS) {
            return false;
        }
        for (uint8_t o = 0; o < d->option_count; o++) {
            owl_r_str8(&r, d->options[o].key, sizeof d->options[o].key);
            d->options[o].value = owl_r_i32(&r);
        }
    }
    if (!owl_r_done(&r)) {
        return false;
    }
    out->count = count;
    return true;
}

int owl_device_pin(const owl_device *d, const char *role)
{
    for (uint8_t i = 0; i < d->pin_count; i++) {
        if (strcmp(d->pins[i].role, role) == 0) {
            return d->pins[i].gpio;
        }
    }
    return -1;
}

int32_t owl_device_option(const owl_device *d, const char *key, int32_t fallback)
{
    for (uint8_t i = 0; i < d->option_count; i++) {
        if (strcmp(d->options[i].key, key) == 0) {
            return d->options[i].value;
        }
    }
    return fallback;
}
