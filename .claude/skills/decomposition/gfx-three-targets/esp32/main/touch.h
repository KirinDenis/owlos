/* the touch chip, raw: 1 while a finger is down, with the chip's own numbers in rx and ry. those are
 * not the screen's pixels yet: align.c turns them into pixels. tp_, not touch_: touch_read is
 * already a name in the ESP32's own librtc.a */
#pragma once

void tp_init(void);
int tp_read(int *rx, int *ry);
