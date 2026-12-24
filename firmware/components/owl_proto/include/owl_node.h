// A controller's devices and their values, made from the wiring it runs: for
// each device the values its driver declares (owl_catalog), then its `state`.
// The firmware and the PC board make them alike; only the drivers differ.
#pragma once

#include <stdbool.h>

#include "owl_catalog.h"
#include "owl_values.h"
#include "owl_wiring.h"

typedef struct {
    owl_wiring wiring;
    owl_values values;
    /** Each device's driver; NULL when the firmware has none of that id. */
    const owl_cat_driver *driver[OWL_MAX_DEVICES];
    /** Each device's first value, and its `state`. */
    int first[OWL_MAX_DEVICES];
    int state[OWL_MAX_DEVICES];
} owl_node;

/** The values of node->wiring as it is now: every device "starting", or "unknown_driver". */
void owl_node_build(owl_node *n);

/** A device's value by name; -1 when it has none. */
int owl_node_value(const owl_node *n, int device, const char *name);

/** An option of a device: the wiring's, else the catalog's default, else fallback. */
int32_t owl_node_option(const owl_node *n, int device, const char *key, int32_t fallback);

/** The devices that are displays, by their places in the wiring; how many. */
int owl_node_displays(const owl_node *n, uint8_t *devices, int max);

/** A display's size after its rotation (the frame the server draws for it); false when it is not a display. */
bool owl_node_display_size(const owl_node *n, int device, int *width, int *height);
