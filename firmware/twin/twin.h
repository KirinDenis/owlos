/* owltwin: the screen a controller draws itself, as the panel's twin draws it (twin.c, docs/ARCHITECTURE.md 11.3) */
#pragma once
#include <stddef.h>
#include <stdint.h>

/* The wiring the controller runs, its bytes as the server sends them (docs/PROTOCOL.md 6): its node, its
 * values cleared. 1 when they read */
int twin_wiring(const uint8_t *bytes, int n);

/* The screen as its firmware holds it: its layout, then its settings (8.1). What the server sent for the
 * screen before is gone. 1 when it reads */
int twin_screen(const uint8_t *bytes, int n);

/* One of the controller's own values as the server last heard it: its words as the panel has them ("21.5",
 * "true", "ok"), and when it came (Unix ms). 1 when the controller has that value */
int twin_value(const char *device, const char *name, const char *text, double at_ms);

/* The other controllers' values on the screen (8.2), come at utc_ms; its histories (8.3). 1 when kept */
int twin_values(const uint8_t *bytes, int n, double utc_ms);
int twin_histories(const uint8_t *bytes, int n);

/* What the server sent for the screen is gone */
void twin_forget(void);

/* The picture as everything stands at utc_ms (Unix ms), online: the controller in a session with the server.
 * 1 when it is to be drawn: it differs from the one drawn last. 0 also when the wiring has no display the
 * screen is for */
int twin_due(double utc_ms, int online);

/* The picture's size and shape, as twin_due made it */
int twin_width(void);
int twin_height(void);
int twin_round(void);

/* The picture twin_due made, drawn: width * height pixels of bytes R G B A, from the top row down - on a
 * one-colour display each white or black, as the panel lights it; NULL when there is none. It stays until
 * the next twin_draw */
const uint8_t *twin_draw(void);

/* Where the grid's cells and the screen's tiles stand on the picture twin_due made, for the panel's screen
 * editor: the grid's columns, its rows and the count of tiles; then each cell, row by row, as x0 y0 x1 y1 in
 * whole pixels (x1, y1 past its last); then each tile, in the screen's order, as its cell x, y, its w by h
 * cells and its x0 y0 x1 y1, as the screen draws it. The count of numbers written into out, which holds
 * most; 0 when there is no picture or they do not fit */
int twin_cells(int16_t *out, int most);
