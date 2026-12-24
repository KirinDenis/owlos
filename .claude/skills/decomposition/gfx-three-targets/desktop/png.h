#pragma once
#include <stdint.h>

/* rgba: w * h pixels, bytes R G B A (A is left out). 1 when the file was written */
int png_write(const char *path, const uint8_t *rgba, int w, int h);
