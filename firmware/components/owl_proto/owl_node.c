#include "owl_node.h"

#include <string.h>

void owl_node_build(owl_node *n)
{
    owl_values_clear(&n->values);
    for (int d = 0; d < n->wiring.count; d++) {
        const owl_device *dev = &n->wiring.devices[d];
        const owl_cat_driver *drv = owl_catalog_find(dev->driver);
        n->driver[d] = drv;
        n->first[d] = n->values.count;
        if (drv != NULL) {
            for (int v = 0; v < drv->value_count; v++) {
                const owl_cat_value *cv = &drv->values[v];
                owl_values_add(&n->values, dev->id, (uint8_t)d, cv->name, cv->type, cv->writable != 0, cv->unit);
            }
        }
        n->state[d] = owl_values_add(&n->values, dev->id, (uint8_t)d, "state", OWL_TEXT, false, "");
        owl_values_set_text(&n->values, n->state[d], drv != NULL ? "starting" : "unknown_driver");
    }
    for (int d = n->wiring.count; d < OWL_MAX_DEVICES; d++) {
        n->driver[d] = NULL;
        n->first[d] = -1;
        n->state[d] = -1;
    }
}

int owl_node_value(const owl_node *n, int device, const char *name)
{
    if (device < 0 || device >= n->wiring.count) {
        return -1;
    }
    return owl_values_find(&n->values, n->wiring.devices[device].id, name);
}

int32_t owl_node_option(const owl_node *n, int device, const char *key, int32_t fallback)
{
    if (device < 0 || device >= n->wiring.count) {
        return fallback;
    }
    int32_t def = owl_catalog_default(n->driver[device], key, fallback);
    return owl_device_option(&n->wiring.devices[device], key, def);
}

int owl_node_displays(const owl_node *n, uint8_t *devices, int max)
{
    int count = 0;
    for (int d = 0; d < n->wiring.count && count < max; d++) {
        if (n->driver[d] != NULL && n->driver[d]->kind == OWL_CAT_DISPLAY && n->wiring.devices[d].place == 0) {
            devices[count++] = (uint8_t)d;
        }
    }
    return count;
}

bool owl_node_display_size(const owl_node *n, int device, int *width, int *height)
{
    if (device < 0 || device >= n->wiring.count || n->driver[device] == NULL || n->driver[device]->kind != OWL_CAT_DISPLAY) {
        return false;
    }
    const owl_cat_driver *drv = n->driver[device];
    int w = drv->width > 0 ? drv->width : 0;
    int h = drv->height > 0 ? drv->height : 0;
    // the options say the size where the catalog has none of its own (and the OLED's height)
    w = (int)owl_node_option(n, device, "width", w);
    h = (int)owl_node_option(n, device, "height", h);
    *width = w;
    *height = h;
    return w > 0 && h > 0;
}
