#include <string.h>

#include "owl_catalog.h"

const owl_cat_driver *owl_catalog_find(const char *id)
{
    for (int i = 0; i < owl_catalog_count; i++) {
        if (strcmp(owl_catalog[i].id, id) == 0) {
            return &owl_catalog[i];
        }
    }
    return NULL;
}

int32_t owl_catalog_default(const owl_cat_driver *d, const char *key, int32_t fallback)
{
    for (int i = 0; d != NULL && i < d->option_count; i++) {
        if (strcmp(d->options[i].key, key) == 0) {
            return d->options[i].fallback;
        }
    }
    return fallback;
}
