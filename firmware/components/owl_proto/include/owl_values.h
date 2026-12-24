// A controller's values (docs/PROTOCOL.md 5, DECLARE): what its devices read
// and take, numbered in the order they are added. The drivers set them; the
// link declares them, reports them and carries out the server's wishes.
#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#include "owl_proto.h"

#define OWL_TEXT_MAX 32

typedef struct {
    const char *device;         // the device's id, kept by the wiring
    const char *name;           // "temperature": the catalog's, never freed
    const char *unit;
    uint8_t type;               // OWL_TEXT, OWL_INT, OWL_FLOAT, OWL_BOOL
    uint8_t writable;           // 1: a person may set it (access write)
    uint8_t owner;              // the device's place in the wiring
    union {
        int32_t i;
        float f;
        bool b;
    } v;
    char text[OWL_TEXT_MAX + 1];
} owl_value;

typedef struct {
    owl_value items[OWL_MAX_VALUES];
    int count;
    uint32_t changed[(OWL_MAX_VALUES + 31) / 32];
    /** +1 whenever the list itself changes: the link declares it again. */
    uint32_t version;
} owl_values;

void owl_values_clear(owl_values *t);

/** A value added at the end; its number, -1 when the list is full. */
int owl_values_add(owl_values *t, const char *device, uint8_t owner, const char *name, uint8_t type,
                   bool writable, const char *unit);

/** A value's number by its device and name; -1 when there is none. */
int owl_values_find(const owl_values *t, const char *device, const char *name);

void owl_values_set_int(owl_values *t, int n, int32_t v);
void owl_values_set_float(owl_values *t, int n, float v);
void owl_values_set_bool(owl_values *t, int n, bool v);
void owl_values_set_text(owl_values *t, int n, const char *v);

bool owl_values_changed(const owl_values *t);
void owl_values_mark_all(owl_values *t);
void owl_values_clear_changed(owl_values *t);

/** One DECLARE entry's bytes. */
size_t owl_value_declare_size(const owl_value *v);

/** The CRC32 of the declaration (all entries, in order); 0 when there are no values. */
uint32_t owl_values_declaration_crc(const owl_values *t);

/** A value's bytes in a REPORT or a SET, after its number. */
size_t owl_value_wire_size(const owl_value *v);
