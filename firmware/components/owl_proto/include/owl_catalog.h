// The drivers as catalog/drivers.json describes them: their pins' roles,
// their options with the defaults, the values each declares. owl_catalog.c is
// made from drivers.json by server/tools/FirmwareCatalog, never by hand; the
// server's unit tests fail when it is not the tool's output.
#pragma once

#include <stdint.h>

enum {
    OWL_CAT_SENSOR,
    OWL_CAT_ACTUATOR,
    OWL_CAT_DISPLAY,
    OWL_CAT_LINK,
};

typedef struct {
    const char *role;
    uint8_t optional;
} owl_cat_pin;

typedef struct {
    const char *key;
    int32_t fallback;           // the catalog's default
} owl_cat_option;

typedef struct {
    const char *name;
    uint8_t type;               // OWL_TEXT, OWL_INT, OWL_FLOAT, OWL_BOOL
    uint8_t writable;
    const char *unit;
} owl_cat_value;

typedef struct {
    const char *id;
    uint8_t kind;
    const owl_cat_pin *pins;
    uint8_t pin_count;
    const owl_cat_option *options;
    uint8_t option_count;
    const owl_cat_value *values;
    uint8_t value_count;
    uint16_t width;             // a display of one size: its size; else 0 (the options say it)
    uint16_t height;
    uint8_t round;
    uint8_t mono;
} owl_cat_driver;

extern const owl_cat_driver owl_catalog[];
extern const int owl_catalog_count;

/** A driver by its id; NULL when the firmware has no such driver. */
const owl_cat_driver *owl_catalog_find(const char *id);

/** An option's default; fallback when the driver has no such option. */
int32_t owl_catalog_default(const owl_cat_driver *d, const char *key, int32_t fallback);
