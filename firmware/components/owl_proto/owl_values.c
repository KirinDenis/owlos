#include "owl_values.h"

#include <string.h>

#include "owl_crc.h"
#include "owl_wire.h"

void owl_values_clear(owl_values *t)
{
    uint32_t version = t->version;
    memset(t, 0, sizeof *t);
    t->version = version + 1;
}

int owl_values_add(owl_values *t, const char *device, uint8_t owner, const char *name, uint8_t type,
                   bool writable, const char *unit)
{
    if (t->count >= OWL_MAX_VALUES) {
        return -1;
    }
    int n = t->count++;
    owl_value *v = &t->items[n];
    memset(v, 0, sizeof *v);
    v->device = device;
    v->name = name;
    v->unit = unit ? unit : "";
    v->type = type;
    v->writable = writable ? 1 : 0;
    v->owner = owner;
    t->changed[n / 32] |= 1u << (n % 32);
    t->version++;
    return n;
}

int owl_values_find(const owl_values *t, const char *device, const char *name)
{
    for (int i = 0; i < t->count; i++) {
        if (strcmp(t->items[i].device, device) == 0 && strcmp(t->items[i].name, name) == 0) {
            return i;
        }
    }
    return -1;
}

static owl_value *at(owl_values *t, int n, uint8_t type)
{
    if (n < 0 || n >= t->count || t->items[n].type != type) {
        return NULL;
    }
    return &t->items[n];
}

static void mark(owl_values *t, int n)
{
    t->changed[n / 32] |= 1u << (n % 32);
}

void owl_values_set_int(owl_values *t, int n, int32_t v)
{
    owl_value *x = at(t, n, OWL_INT);
    if (x && x->v.i != v) {
        x->v.i = v;
        mark(t, n);
    }
}

void owl_values_set_float(owl_values *t, int n, float v)
{
    owl_value *x = at(t, n, OWL_FLOAT);
    if (x && memcmp(&x->v.f, &v, sizeof v) != 0) {
        x->v.f = v;
        mark(t, n);
    }
}

void owl_values_set_bool(owl_values *t, int n, bool v)
{
    owl_value *x = at(t, n, OWL_BOOL);
    if (x && x->v.b != v) {
        x->v.b = v;
        mark(t, n);
    }
}

void owl_values_set_text(owl_values *t, int n, const char *v)
{
    owl_value *x = at(t, n, OWL_TEXT);
    if (x && strncmp(x->text, v, OWL_TEXT_MAX) != 0) {
        strncpy(x->text, v, OWL_TEXT_MAX);
        x->text[OWL_TEXT_MAX] = 0;
        mark(t, n);
    }
}

bool owl_values_changed(const owl_values *t)
{
    for (size_t i = 0; i < sizeof t->changed / sizeof t->changed[0]; i++) {
        if (t->changed[i] != 0) {
            return true;
        }
    }
    return false;
}

void owl_values_mark_all(owl_values *t)
{
    for (int n = 0; n < t->count; n++) {
        mark(t, n);
    }
}

void owl_values_clear_changed(owl_values *t)
{
    memset(t->changed, 0, sizeof t->changed);
}

size_t owl_value_declare_size(const owl_value *v)
{
    return owl_str8_size(v->device) + owl_str8_size(v->name) + 2 + owl_str8_size(v->unit);
}

uint32_t owl_values_declaration_crc(const owl_values *t)
{
    if (t->count == 0) {
        return 0;
    }
    uint32_t crc = 0;
    for (int i = 0; i < t->count; i++) {
        const owl_value *v = &t->items[i];
        uint8_t entry[300];
        owl_w w;
        owl_w_init(&w, entry, sizeof entry);
        owl_w_str8(&w, v->device);
        owl_w_str8(&w, v->name);
        owl_w_u8(&w, v->type);
        owl_w_u8(&w, v->writable);
        owl_w_str8(&w, v->unit);
        crc = owl_crc32(crc, entry, w.len);
    }
    return crc;
}

size_t owl_value_wire_size(const owl_value *v)
{
    switch (v->type) {
    case OWL_INT:
    case OWL_FLOAT:
        return 4;
    case OWL_BOOL:
        return 1;
    default:
        return owl_str8_size(v->text);
    }
}
