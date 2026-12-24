/* the web target: the scene built for WebAssembly with Emscripten. the page (index.html) calls
 * web_frame with its clock every animation frame and puts the pixels on a canvas; its pointer is
 * the finger. the frame is drawn in 24-row strips, as the 2.8" CYD draws it: the same calls, the
 * same picture. nothing else of the browser is in here */
#include <emscripten.h>
#include "scene.h"

#define STRIP 24

static uint32_t s_strip[GFX_W * STRIP];
static uint8_t  s_rgba[GFX_W * GFX_H * 4];   /* bytes R G B A, what a canvas takes */

EMSCRIPTEN_KEEPALIVE int web_width(void)
{
    return GFX_W;
}

EMSCRIPTEN_KEEPALIVE int web_height(void)
{
    return GFX_H;
}

EMSCRIPTEN_KEEPALIVE void web_init(void)
{
    scene_init();
}

EMSCRIPTEN_KEEPALIVE uint8_t *web_frame(double now_ms)
{
    scene_frame((uint32_t)now_ms);
    for (int y0 = 0; y0 < GFX_H; y0 += STRIP) {
        canvas_t cv = { s_strip, y0, y0 + STRIP <= GFX_H ? STRIP : GFX_H - y0 };
        scene_strip(&cv);
        gfx_rgba(&cv, s_rgba + y0 * GFX_W * 4);
    }
    return s_rgba;
}

EMSCRIPTEN_KEEPALIVE void web_touch(int x, int y, int down)
{
    scene_touch(x, y, down);
}
