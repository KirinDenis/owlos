/* the PC target: the scene runs through a fixed session (time passes, a finger taps) and every
 * shot is written as a PNG. no window, no library: what a person and an agent both can look at.
 *
 *   desktop.exe                 shots into shots\<scene>\
 *   desktop.exe <folder>        shots there
 *   desktop.exe <folder> film   a film too: a frame every 40 ms for 12 s, film\0000.png on,
 *                               for ffmpeg -framerate 25 -i film\%04d.png film.mp4
 *
 * each shot is drawn three times, in 24-row strips as the 2.8" CYD draws it, in 12-row halves as its
 * two cores draw them, and as one strip of the whole screen, and the three must be the same pixel
 * for pixel: a scene_strip that changes anything shows up here at once. the run prints SAME or the
 * first row that differs, and exits 1 on a difference */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include "scene.h"
#include "png.h"
#ifdef _WIN32
#include <direct.h>
#define make_dir(p) _mkdir(p)
#else
#include <sys/stat.h>
#define make_dir(p) mkdir((p), 0755)
#endif

#define STRIP   24                    /* rows a strip, as on the 2.8" CYD */
#define FRAME   40                    /* ms a frame, about what the CYD makes */

static uint32_t s_strips[GFX_W * GFX_H];   /* the frame drawn strip by strip */
static uint32_t s_halves[GFX_W * GFX_H];   /* in half strips, as two cores draw it */
static uint32_t s_whole[GFX_W * GFX_H];    /* the same frame in one strip */
static uint8_t  s_rgba[GFX_W * GFX_H * 4];
static uint32_t s_now;                     /* the session's clock, ms */
static int      s_bad;

/* time goes on to `to`, a frame every 40 ms, as it would on a board */
static void run_to(uint32_t to)
{
    while (s_now + FRAME <= to) {
        s_now += FRAME;
        scene_frame(s_now);
    }
    if (s_now < to) {
        s_now = to;
        scene_frame(s_now);
    }
}

static void draw(uint32_t *px, int rows)
{
    for (int y0 = 0; y0 < GFX_H; y0 += rows) {
        canvas_t cv = { px + y0 * GFX_W, y0, y0 + rows <= GFX_H ? rows : GFX_H - y0 };
        scene_strip(&cv);
    }
}

/* the round glass shows only its circle: the PNG gets the bezel's black outside it, as a person sees
 * the board. the compare runs on the whole square, the scene draws all of it */
static void glass(uint8_t *rgba)
{
    if (!GFX_ROUND) {
        return;
    }
    const float c = (GFX_W - 1) * 0.5f, r = GFX_W * 0.5f;
    for (int y = 0; y < GFX_H; y++) {
        for (int x = 0; x < GFX_W; x++) {
            float dx = (float)x - c, dy = (float)y - c;
            float in = r - sqrtf(dx * dx + dy * dy);     /* how far inside the edge, pixels */
            if (in < 1.0f) {
                float k = in > 0.0f ? in : 0.0f;
                uint8_t *p = rgba + 4 * (y * GFX_W + x);
                p[0] = (uint8_t)(p[0] * k);
                p[1] = (uint8_t)(p[1] * k);
                p[2] = (uint8_t)(p[2] * k);
            }
        }
    }
}

/* the frame drawn in three ways must be one picture: in 24-row strips as the 2.8" CYD draws it, in
 * 12-row halves as its two cores draw them, and as one strip of the whole screen. the first row
 * where any two differ, or -1 */
static int differs(void)
{
    draw(s_strips, STRIP);
    draw(s_halves, STRIP / 2);
    draw(s_whole, GFX_H);
    for (int i = 0; i < GFX_W * GFX_H; i++) {
        if (s_strips[i] != s_whole[i] || s_halves[i] != s_whole[i]) {
            return i / GFX_W;
        }
    }
    return -1;
}

static void shot(const char *dir, const char *name)
{
    int diff = differs();
    canvas_t all = { s_strips, 0, GFX_H };
    gfx_rgba(&all, s_rgba);
    glass(s_rgba);
    char path[512];
    snprintf(path, sizeof path, "%s/%s.png", dir, name);
    if (!png_write(path, s_rgba, GFX_W, GFX_H)) {
        printf("could not write %s\n", path);
        s_bad = 1;
        return;
    }
    if (diff < 0) {
        printf("%-28s %6u ms  strips SAME\n", name, (unsigned)s_now);
    } else {
        printf("%-28s %6u ms  strips DIFFER from row %d\n", name, (unsigned)s_now, diff);
        s_bad = 1;
    }
}

static void tap(int x, int y)
{
    scene_touch(x, y, 1);
    run_to(s_now + 120);
    scene_touch(x, y, 0);
}

int main(int argc, char **argv)
{
    char dir[400];
    if (argc > 1) {
        snprintf(dir, sizeof dir, "%s", argv[1]);
    } else {
        make_dir("shots");
        snprintf(dir, sizeof dir, "shots/%s", scene_name());
    }
    make_dir(dir);
    printf("%s, %dx%d, shots in %s\n", scene_name(), GFX_W, GFX_H, dir);

    scene_init();
    scene_frame(0);
    shot(dir, "01-start");
    run_to(3000);
    shot(dir, "02-three-seconds");
    run_to(6000);
    scene_touch(GFX_W * 3 / 10, GFX_H * 45 / 100, 1);   /* a finger comes down and stays */
    run_to(6200);
    shot(dir, "03-finger-down");
    scene_touch(GFX_W * 3 / 10, GFX_H * 45 / 100, 0);
    run_to(8000);
    shot(dir, "04-after-the-tap");
    run_to(12000);
    shot(dir, "05-twelve-seconds");
    tap(GFX_W * 7 / 10, GFX_H * 30 / 100);
    run_to(14000);
    shot(dir, "06-second-tap");
    run_to(30000);
    shot(dir, "07-half-a-minute");

    if (argc > 2 && !strcmp(argv[2], "film")) {
        char fdir[512];
        snprintf(fdir, sizeof fdir, "%s/film", dir);
        make_dir(fdir);
        scene_init();
        s_now = 0;
        scene_frame(0);
        for (int i = 0; i < 300; i++) {
            if (i == 100) {
                scene_touch(GFX_W / 3, GFX_H / 2, 1);
            }
            if (i == 104) {
                scene_touch(GFX_W / 3, GFX_H / 2, 0);
            }
            run_to((uint32_t)i * FRAME);
            draw(s_strips, STRIP);
            canvas_t all = { s_strips, 0, GFX_H };
            gfx_rgba(&all, s_rgba);
            glass(s_rgba);
            char path[600];
            snprintf(path, sizeof path, "%s/%04d.png", fdir, i);
            png_write(path, s_rgba, GFX_W, GFX_H);
        }
        printf("film: 300 frames in %s\n", fdir);
    }
    return s_bad;
}
