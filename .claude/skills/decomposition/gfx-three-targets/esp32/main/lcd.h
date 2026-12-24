/* the screen: its SPI bus, its start-up commands, the strips going out by DMA */
#pragma once
#include "gfx.h"

/* the bus, the start-up as profile p, the backlight on */
void lcd_init(int profile);
/* the start-ups this board's screen may want: three on the CYD (three revisions are sold under one
 * name), one on the round board */
int lcd_profiles(void);
const char *lcd_profile_name(void);
/* start the screen again as profile p. between frames */
void lcd_profile(int p);
/* a strip leaves: dithered to RGB565 into a DMA buffer and sent. it returns while the strip is still
 * going out, so the next one is drawn meanwhile */
void lcd_strip(const canvas_t *cv);
/* strips that waited over 200 ms for the one before: 0 on a healthy bus */
unsigned lcd_late(void);
/* until the strip going out has gone: a touch chip on the screen's bus asks only then */
void lcd_wait_idle(void);
