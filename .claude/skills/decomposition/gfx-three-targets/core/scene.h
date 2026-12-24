/* scene - what a picture gives the three targets, and all a target knows about it.
 * the ESP32 (esp32/main/main.c), the PC (desktop/main.c) and the web page (web/main.c) each call
 * these four, and nothing else of the scene. a scene has no hardware in it: time comes in as a
 * number, a finger as a point, pixels leave through the strips. so the same C runs on all three.
 *
 *   scene_init()          once, at the start
 *   scene_frame(now)      once a frame, before its strips: move the world on to now, then work out
 *                         everything the strips will need (positions, shapes, colours)
 *   scene_strip(cv)       many times a frame, one strip of rows at a time, top to bottom. it only
 *                         reads what scene_frame left and draws. it must change nothing: a strip
 *                         may be drawn by either core, and the PC draws a frame in one strip
 *   scene_touch(x, y, d)  a finger: d 1 while it is down, 0 once it is lifted. screen pixels
 *
 * the same now gives the same picture on one build: a PC run is a test, two runs compare pixel
 * for pixel. builds for other chips may differ in the last bit of a float, not in what is seen */
#pragma once
#include <stdint.h>
#include "gfx.h"

const char *scene_name(void);
void scene_init(void);
void scene_frame(uint32_t now_ms);
void scene_strip(canvas_t *cv);
void scene_touch(int x, int y, int down);
