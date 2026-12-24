/* hud: the round instrument of a gauge, as the Air Quality UI's core/ui_hud.c draws its own - a glass disc in a
 * lit ring, the scale's ticks inside it, a track, and the value as an arc along it, dim at its start and bright
 * at its head - standing still: a data screen does not fidget, so no glint runs round the bezel and the head of
 * the arc does not breathe. The scale runs from -135 to 135 degrees, 0 up, clockwise. */
#pragma once

#include "look.h"

/* the scale's angle for a share of it from 0 to 1 */
float hud_deg(float share);

/* the glass and its ring, r its radius */
void hud_bezel(canvas_t *cv, const look_ink *ink, float cx, float cy, float r);

/* the ticks inside the ring from lo to hi: a long one every major, minor short ones between */
void hud_ticks(canvas_t *cv, const look_ink *ink, float cx, float cy, float r, float lo, float hi, float major, int minor);

/* the track the arc runs in, from r0 to r1 */
void hud_track(canvas_t *cv, const look_ink *ink, float cx, float cy, float r0, float r1);

/* the arc of the value from the share f0 of the scale to f1, in col, its head a lit point */
void hud_arc(canvas_t *cv, const look_ink *ink, float cx, float cy, float r0, float r1, float f0, float f1, uint32_t col);

/* a step for a scale of about lines marks over span: 1, 2, 2.5 or 5 times a power of ten */
float hud_step(float span, int lines);
