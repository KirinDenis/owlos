// The OWLOS firmware's protocol on a PC: owl_proto as the boards run it, its
// devices made up, against a real server over UDP. For the server's rig and
// for anyone who wants to watch a controller without one.
//
//   owlpc --line-file FILE [--seconds N] [--out FOLDER] [--loss SHARE] [--chip esp32] [--screen FILE]
//         [--signer TEXT] [--ota FILE] [--ota-back]
//
// FILE holds the setup line (owl1 ...): the line is a key, so it is never an
// argument a process list shows. "--line-file -" takes it from the input
// instead: then the board runs while that input stays open, and a program that
// started it closes it to stop it (the server's rig does). --out writes each
// display's picture as a BMP when it comes, before the line that says so.
// --loss drops that share of the packets both ways, to make the retries work.
// --screen draws a display itself, as a firmware built with that screen does
// (owl_built): FILE is the server's GET /api/things/{id}/screens/{device}/built.bin,
// its HELLO names it, the server sends its settings, not frames, while its
// layout is the one built - and the picture goes to --out as the frames do.
// --ota takes a firmware over the air (docs/PROTOCOL.md 12) into FILE, as a
// board writes its other app slot: --signer is whose firmware it takes (22
// characters of base64url, what a board is given over USB), and its signature
// is checked by the same C a board runs. Then it "restarts into it": its HELLO
// says the version the firmware's header names (esp_app_desc_t). --ota-back:
// as a firmware that did not reach its server would, it comes back with the
// version it had (ESP-IDF's rollback).
// The last line it prints is "summary" and its counts.
#define _CRT_SECURE_NO_WARNINGS
#define NOGDI                               // no GDI here: its RGB is owl_gfx's (owl_built draws with it)
#include <math.h>
#include <time.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>

#include "owl_built.h"
#include "owl_crc.h"
#include "owl_link.h"
#include "owl_node.h"
#include "owl_port.h"
#include "owl_version.h"

#pragma comment(lib, "ws2_32.lib")

static owl_link link_;
static owl_node node;
static SOCKET sock = INVALID_SOCKET;
static struct sockaddr_in server;
static double loss;
static uint32_t lose_state = 1;
static const char *out_dir;
static uint64_t born;
static uint64_t last_sim;
/* a PC keeps no count of its starts: the clock's seconds make each run newer than the last */
static uint32_t boot_count;
static int restarts;
static int line_on_input;

/* a firmware over the air (--ota): the file it goes to, and the version it says after the restart into it */
static const char *ota_path;
static bool ota_back;
static FILE *ota_file;
static uint32_t ota_size;
static char running[33] = OWLOS_VERSION;
static char kept_version[33];

/* a display's picture as it comes, and its size */
static uint16_t *canvas;
static uint32_t canvas_at;
static int canvas_w;
static int canvas_h;

/* the screen it draws itself (--screen), as a firmware built with it does */
static bool own_on;
static owl_built_run own;
static owl_built_frame own_frame;
static uint64_t own_next;
static int own_draws;
static bool simulated;

static uint64_t now_ms(void)
{
    return GetTickCount64();
}

static int lose(void)
{
    if (loss <= 0) {
        return 0;
    }
    lose_state = lose_state * 1103515245u + 12345u;
    return ((lose_state >> 8) & 0xFFFF) / 65536.0 < loss;
}

static void send_packet(void *ctx, const uint8_t *packet, size_t len)
{
    (void)ctx;
    if (!lose()) {
        sendto(sock, (const char *)packet, (int)len, 0, (const struct sockaddr *)&server, sizeof server);
    }
}

static void health(void *ctx, owl_health *h)
{
    (void)ctx;
    h->uptime = (uint32_t)((now_ms() - born) / 1000);
    h->heap = 182000;
    h->heap_min = 151000;
    h->rssi = -58;
    h->channel = 6;
    h->ip[0] = 192;
    h->ip[1] = 168;
    h->ip[2] = 1;
    h->ip[3] = 77;
    strcpy(h->ssid, "pcnet");
    h->bssid[0] = 0x02;
    h->temp = 415;
}

static void said(void *ctx, const char *what)
{
    (void)ctx;
    printf("%s\n", what);
    fflush(stdout);
}

static void wish(void *ctx, int value)
{
    (void)ctx;
    (void)value;                            // the link set it already: a made-up relay is what it is told
}

static void displays_to_link(void)
{
    uint8_t devices[OWL_MAX_DISPLAYS];
    int n = owl_node_displays(&node, devices, OWL_MAX_DISPLAYS);
    owl_link_displays(&link_, devices, n);
}

static uint8_t keep_wiring(void *ctx, const uint8_t *bytes, size_t len, uint32_t crc)
{
    (void)ctx;
    static owl_wiring fresh;
    if (!owl_wiring_decode(bytes, len, &fresh)) {
        return OWL_DONE_UNUSABLE;
    }
    node.wiring = fresh;
    owl_node_build(&node);
    link_.wiring_crc = node.wiring.count == 0 ? 0 : crc;
    displays_to_link();
    if (own_on && owl_built_wire(&own, 1, &node) > 0) {
        owl_link_display_shows(&link_, (uint8_t)own.place, own.screen.settings_crc);   // what it draws: its settings
    }
    printf("wiring kept: %d devices\n", node.wiring.count);
    return OWL_DONE_KEPT;
}

static uint8_t keep_screen(void *ctx, uint8_t device, const uint8_t *bytes, size_t len, uint32_t crc)
{
    (void)ctx;
    if (!own_on || own.place != device) {
        return OWL_DONE_UNUSABLE;
    }
    uint8_t result = owl_built_settings(&own.screen, bytes, len);
    if (result == OWL_DONE_KEPT) {
        owl_built_forget(&own);             // what came for the settings before: the server sends it again
        own.itself = true;
        own.again = true;
        own_next = 0;
    }
    printf("screen settings for %s %s: %08x\n", own.screen.device, result == OWL_DONE_KEPT ? "kept" : "refused", (unsigned)crc);
    return result;
}

/* the server's time, as the link keeps it since it came: Unix ms; OWL_NO_TIME before */
static int64_t utc_of(uint64_t now)
{
    return link_.server_ms != 0 ? (int64_t)(link_.server_ms + (now - link_.server_ms_at)) : OWL_NO_TIME;
}

/* what only the server knows for the screen it draws itself: its other controllers' values, its histories */
static uint8_t keep_values(void *ctx, uint8_t device, const uint8_t *bytes, size_t len)
{
    (void)ctx;
    if (!own_on || own.place != device || !own.itself) {
        return OWL_DONE_UNUSABLE;
    }
    uint8_t result = owl_built_take_values(&own, bytes, len, utc_of(now_ms()));
    own_next = result == OWL_DONE_KEPT ? 0 : own_next;
    int count = 0;
    for (int i = 0; result == OWL_DONE_KEPT && i < own.screen.tile_n; i++) {
        count += own.news->others[i].known ? 1 : 0;
    }
    printf("screen values for %s %s: %d of other controllers, %u bytes\n", own.screen.device, result == OWL_DONE_KEPT ? "kept" : "refused",
           count, (unsigned)len);
    return result;
}

static uint8_t keep_histories(void *ctx, uint8_t device, const uint8_t *bytes, size_t len)
{
    (void)ctx;
    if (!own_on || own.place != device || !own.itself) {
        return OWL_DONE_UNUSABLE;
    }
    uint8_t result = owl_built_take_histories(&own, bytes, len);
    own_next = result == OWL_DONE_KEPT ? 0 : own_next;
    printf("screen histories for %s %s: %d steps, %u bytes\n", own.screen.device, result == OWL_DONE_KEPT ? "kept" : "refused",
           result == OWL_DONE_KEPT ? own.news->point_n : 0, (unsigned)len);
    return result;
}

/* a new picture for the display: the canvas at its size */
static bool canvas_begin(uint8_t device, uint32_t *pixels)
{
    int w;
    int h;
    if (!owl_node_display_size(&node, device, &w, &h)) {
        return false;
    }
    free(canvas);
    canvas = (uint16_t *)calloc((size_t)w * h, sizeof(uint16_t));
    if (canvas == NULL) {
        return false;
    }
    canvas_w = w;
    canvas_h = h;
    canvas_at = 0;
    *pixels = (uint32_t)(w * h);
    return true;
}

static bool frame_begin(void *ctx, uint8_t device, uint32_t *pixels)
{
    (void)ctx;
    if (own_on && own.place == device && own.itself) {
        own.itself = false;
        owl_built_forget(&own);
        printf("the server draws %s now\n", own.screen.device);
    }
    return canvas_begin(device, pixels);
}

static void frame_pixels(void *ctx, uint8_t device, const uint16_t *px, size_t n)
{
    (void)ctx;
    (void)device;
    for (size_t i = 0; i < n && canvas_at < (uint32_t)(canvas_w * canvas_h); i++) {
        canvas[canvas_at++] = px[i];
    }
}

static void put32(FILE *f, uint32_t v)
{
    fputc((int)(v & 255), f);
    fputc((int)((v >> 8) & 255), f);
    fputc((int)((v >> 16) & 255), f);
    fputc((int)(v >> 24), f);
}

static void write_bmp(const char *path)
{
    FILE *f = fopen(path, "wb");
    if (f == NULL) {
        return;
    }
    uint32_t row = (uint32_t)((canvas_w * 3 + 3) & ~3);
    fputc('B', f);
    fputc('M', f);
    put32(f, 54 + row * (uint32_t)canvas_h);
    put32(f, 0);
    put32(f, 54);
    put32(f, 40);
    put32(f, (uint32_t)canvas_w);
    put32(f, (uint32_t)canvas_h);
    put32(f, 1 | (24u << 16));
    put32(f, 0);
    put32(f, row * (uint32_t)canvas_h);
    put32(f, 2835);
    put32(f, 2835);
    put32(f, 0);
    put32(f, 0);
    for (int y = canvas_h - 1; y >= 0; y--) {
        for (int x = 0; x < canvas_w; x++) {
            uint16_t c = canvas[y * canvas_w + x];
            int r = (c >> 11) & 31;
            int g = (c >> 5) & 63;
            int b = c & 31;
            fputc((b << 3) | (b >> 2), f);
            fputc((g << 2) | (g >> 4), f);
            fputc((r << 3) | (r >> 2), f);
        }
        for (uint32_t pad = (uint32_t)canvas_w * 3; pad < row; pad++) {
            fputc(0, f);
        }
    }
    fclose(f);
}

/* the picture in the canvas, as a BMP in --out: written whole under another name, then put in place, so a
   reader never sees half a picture */
static void canvas_out(int device)
{
    if (out_dir != NULL) {
        char path[MAX_PATH];
        char part[MAX_PATH];
        snprintf(path, sizeof path, "%s\\%s.bmp", out_dir, node.wiring.devices[device].id);
        snprintf(part, sizeof part, "%s.part", path);
        write_bmp(part);
        MoveFileExA(part, path, MOVEFILE_REPLACE_EXISTING);
    }
}

static void frame_end(void *ctx, uint8_t device, bool kept)
{
    (void)ctx;
    if (kept) {
        canvas_out(device);
        uint32_t crc = owl_crc32(0, canvas, (size_t)canvas_w * canvas_h * 2);
        printf("frame for %s: %dx%d, frame %08x, pixels %08x\n", node.wiring.devices[device].id, canvas_w, canvas_h, (unsigned)link_.tr_crc, (unsigned)crc);
    } else {
        printf("frame for %s not kept\n", device < node.wiring.count ? node.wiring.devices[device].id : "?");
    }
}

/* the PC's "other app slot": a file, as big as a board's (firmware/partitions.csv) */
#define OTA_SLOT 0x1E0000u

static bool firmware_begin(void *ctx, uint32_t size)
{
    (void)ctx;
    if (ota_file != NULL) {
        fclose(ota_file);
        ota_file = NULL;
    }
    char part[MAX_PATH];
    snprintf(part, sizeof part, "%s.part", ota_path);
    ota_file = size <= OTA_SLOT ? fopen(part, "wb") : NULL;
    ota_size = size;
    printf("firmware over the air: %u bytes%s\n", (unsigned)size, ota_file != NULL ? "" : ", no slot holds it");
    return ota_file != NULL;
}

static bool firmware_write(void *ctx, const uint8_t *bytes, size_t len)
{
    (void)ctx;
    return ota_file != NULL && fwrite(bytes, 1, len, ota_file) == len;
}

/* the version an ESP-IDF app names in its header: esp_app_desc_t after the image's and its first segment's
   headers - its magic at 32, its version at 48 */
static bool image_version(const char *path, char out[33])
{
    uint8_t head[80];
    FILE *f = fopen(path, "rb");
    size_t n = f != NULL ? fread(head, 1, sizeof head, f) : 0;
    if (f != NULL) {
        fclose(f);
    }
    static const uint8_t magic[4] = {0x32, 0x54, 0xCD, 0xAB};
    if (n < 80 || head[0] != 0xE9 || memcmp(head + 32, magic, 4) != 0) {
        return false;
    }
    memcpy(out, head + 48, 32);
    out[32] = 0;
    return out[0] != 0;
}

static uint8_t firmware_end(void *ctx, bool keep)
{
    (void)ctx;
    char part[MAX_PATH];
    snprintf(part, sizeof part, "%s.part", ota_path);
    if (ota_file != NULL) {
        fclose(ota_file);
        ota_file = NULL;
    }
    char version[33];
    if (keep && !image_version(part, version)) {
        printf("firmware over the air: not an app a board runs\n");
        keep = false;
    }
    if (!keep) {
        DeleteFileA(part);
        return OWL_DONE_UNUSABLE;
    }
    MoveFileExA(part, ota_path, MOVEFILE_REPLACE_EXISTING);
    memcpy(kept_version, version, sizeof kept_version);
    printf("firmware over the air: kept %u bytes, firmware %s\n", (unsigned)ota_size, kept_version);
    return OWL_DONE_KEPT;
}

static void restart(void *ctx)
{
    (void)ctx;
    if (kept_version[0] != 0 && ota_back) {
        printf("the new firmware %s did not reach its server: back to %s\n", kept_version, running);
    } else if (kept_version[0] != 0) {
        memcpy(running, kept_version, sizeof running);
        printf("restarted into firmware %s, on trial\n", running);
    }
    kept_version[0] = 0;
    boot_count++;
    restarts++;
    link_.boot = boot_count;
    link_.reset = 3;                        // ESP_RST_SW
    owl_link_start(&link_, now_ms());
}

static void own_put(void *ctx, const uint16_t *px, size_t n)
{
    (void)ctx;
    frame_pixels(NULL, 0, px, n);
}

/* the screen it draws itself, drawn again when what it shows changed: its own values, the clock */
static void draw_own(uint64_t now)
{
    int w;
    int h;
    if (!own_on || now < own_next || !own.itself || own.place < 0 || !owl_node_display_size(&node, own.place, &w, &h)) {
        return;
    }
    own_next = now + 1000;
    int32_t ages[OWL_MAX_DEVICES];
    for (int d = 0; d < node.wiring.count; d++) {
        ages[d] = simulated ? 0 : -1;        // made-up readings come every second
    }
    const int64_t utc = utc_of(now);
    own_frame.picture.w = w;
    own_frame.picture.h = h;
    own_frame.picture.round = node.driver[own.place]->round != 0;
    own_frame.picture.mono = node.driver[own.place]->mono != 0;
    if (!owl_built_due(&own, &node, ages, utc, link_.stage == OWL_LINK_SESSION, &own_frame)) {
        return;
    }
    uint32_t pixels;
    static uint32_t work[3840];
    static uint16_t out[3840];
    if (!canvas_begin((uint8_t)own.place, &pixels)) {
        return;
    }
    owl_built_draw(&own_frame.picture, work, out, 3840, own_put, NULL);
    own.signature = own_frame.signature;
    own.again = false;
    own_draws++;
    canvas_out(own.place);
    uint32_t crc = owl_crc32(0, canvas, (size_t)canvas_w * canvas_h * 2);
    printf("screen for %s: %dx%d, settings %08x, pixels %08x\n", own.screen.device, canvas_w, canvas_h, (unsigned)own.screen.settings_crc,
           (unsigned)crc);
}

/* a screen as a build holds it, from a file: its layout, then its first settings */
static bool read_screen(const char *path)
{
    static uint8_t blob[8192];
    FILE *f = fopen(path, "rb");
    if (f == NULL) {
        return false;
    }
    size_t n = fread(blob, 1, sizeof blob, f);
    fclose(f);
    return n > 0 && n < sizeof blob && owl_built_from(&own.screen, blob, n);
}

/* made-up readings that move: what each sensor of the wiring would say */
static void simulate(uint64_t now)
{
    double t = (double)(now - born) / 1000.0;
    for (int d = 0; d < node.wiring.count; d++) {
        const char *drv = node.wiring.devices[d].driver;
        double wave = sin(t / 30.0 + d);
        int v;
        if ((v = owl_node_value(&node, d, "temperature")) >= 0) {
            owl_values_set_float(&node.values, v, (float)(21.5 + d + wave));
        }
        if ((v = owl_node_value(&node, d, "humidity")) >= 0) {
            owl_values_set_float(&node.values, v, (float)(45.0 + 5.0 * wave));
        }
        if ((v = owl_node_value(&node, d, "pressure")) >= 0) {
            owl_values_set_float(&node.values, v, (float)(1013.2 + wave));
        }
        if ((v = owl_node_value(&node, d, "light")) >= 0) {
            owl_values_set_float(&node.values, v, (float)(300.0 + 200.0 * wave));
        }
        if ((v = owl_node_value(&node, d, "raw")) >= 0) {
            owl_values_set_int(&node.values, v, (int32_t)(2048 + 1000 * wave));
        }
        if ((v = owl_node_value(&node, d, "volts")) >= 0) {
            owl_values_set_float(&node.values, v, (float)(1.65 + 0.8 * wave));
        }
        if ((v = owl_node_value(&node, d, "online")) >= 0) {
            owl_values_set_bool(&node.values, v, false);     // no partner on a PC
        }
        if (node.state[d] >= 0 && node.driver[d] != NULL) {
            bool partner = node.wiring.devices[d].place != 0 || strcmp(drv, "partner") == 0;
            owl_values_set_text(&node.values, node.state[d], partner ? "no_answer" : "ok");
        }
    }
    simulated = node.wiring.count > 0;
}

/* the setup line: the first line of the file, or of the input for "-" */
static int read_line(const char *path, char *line, size_t cap)
{
    line_on_input = strcmp(path, "-") == 0;
    FILE *f = line_on_input ? stdin : fopen(path, "rb");
    if (f == NULL) {
        return 0;
    }
    int got = fgets(line, (int)cap, f) != NULL;
    if (!line_on_input) {
        fclose(f);
    }
    return got;
}

/* with the line on its input from a pipe, the board runs as long as the pipe is open */
static int input_closed(void)
{
    if (!line_on_input) {
        return 0;
    }
    HANDLE in = GetStdHandle(STD_INPUT_HANDLE);
    DWORD ready = 0;
    return GetFileType(in) == FILE_TYPE_PIPE && !PeekNamedPipe(in, NULL, 0, NULL, &ready, NULL);
}

int main(int argc, char **argv)
{
    const char *line_file = NULL;
    int seconds = 0;
    const char *chip = "esp32";
    const char *screen = NULL;
    const char *signer = NULL;
    setvbuf(stdout, NULL, _IONBF, 0);       // a program reading the pipe sees each line as it is said
    for (int i = 1; i < argc; i++) {
        if (strcmp(argv[i], "--line-file") == 0 && i + 1 < argc) {
            line_file = argv[++i];
        } else if (strcmp(argv[i], "--seconds") == 0 && i + 1 < argc) {
            seconds = atoi(argv[++i]);
        } else if (strcmp(argv[i], "--out") == 0 && i + 1 < argc) {
            out_dir = argv[++i];
        } else if (strcmp(argv[i], "--loss") == 0 && i + 1 < argc) {
            loss = atof(argv[++i]);
        } else if (strcmp(argv[i], "--chip") == 0 && i + 1 < argc) {
            chip = argv[++i];
        } else if (strcmp(argv[i], "--screen") == 0 && i + 1 < argc) {
            screen = argv[++i];
        } else if (strcmp(argv[i], "--signer") == 0 && i + 1 < argc) {
            signer = argv[++i];
        } else if (strcmp(argv[i], "--ota") == 0 && i + 1 < argc) {
            ota_path = argv[++i];
        } else if (strcmp(argv[i], "--ota-back") == 0) {
            ota_back = true;
        } else {
            fprintf(stderr, "owlpc --line-file FILE|- [--seconds N] [--out FOLDER] [--loss SHARE] [--chip esp32] [--screen FILE]"
                            " [--signer TEXT] [--ota FILE] [--ota-back]\n");
            return 2;
        }
    }
    if (screen != NULL && !read_screen(screen)) {
        fprintf(stderr, "the --screen file is not a screen a controller draws\n");
        return 2;
    }
    own_on = screen != NULL;
    own.place = -1;

    char text[512];
    owl_setup setup;
    if (line_file == NULL || !read_line(line_file, text, sizeof text) || !owl_setup_parse(text, &setup)) {
        fprintf(stderr, "no setup line that reads in the --line-file\n");
        return 2;
    }
    SecureZeroMemory(text, sizeof text);

    WSADATA wsa;
    WSAStartup(MAKEWORD(2, 2), &wsa);
    struct addrinfo hints;
    memset(&hints, 0, sizeof hints);
    hints.ai_family = AF_INET;
    hints.ai_socktype = SOCK_DGRAM;
    struct addrinfo *found = NULL;
    char port[8];
    snprintf(port, sizeof port, "%u", (unsigned)setup.port);
    if (getaddrinfo(setup.host, port, &hints, &found) != 0 || found == NULL) {
        fprintf(stderr, "the server's host does not resolve\n");
        return 3;
    }
    memcpy(&server, found->ai_addr, sizeof server);
    freeaddrinfo(found);
    sock = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);

    born = now_ms();
    boot_count = (uint32_t)time(NULL);
    owl_link_init(&link_);
    memcpy(link_.id, setup.id, OWL_ID);
    memcpy(link_.secret, setup.secret, OWL_SECRET);
    SecureZeroMemory(&setup.secret, sizeof setup.secret);
    link_.chip = chip;
    link_.firmware = running;
    link_.board = "PC board";
    link_.mac[0] = 0x02;                    // a locally made MAC, from the id
    memcpy(link_.mac + 1, link_.id + 11, 5);
    link_.boot = boot_count;
    link_.reset = 1;                        // ESP_RST_POWERON
    link_.values = &node.values;
    link_.hooks.send = send_packet;
    link_.hooks.health = health;
    link_.hooks.said = said;
    link_.hooks.wish = wish;
    link_.hooks.wiring = keep_wiring;
    link_.hooks.frame_begin = frame_begin;
    link_.hooks.frame_pixels = frame_pixels;
    link_.hooks.frame_end = frame_end;
    link_.hooks.restart = restart;
    if (signer != NULL && !owl_signer_parse(signer, link_.signer)) {
        fprintf(stderr, "the --signer does not read: 22 characters of base64url\n");
        return 2;
    }
    if (ota_path != NULL) {
        link_.hooks.firmware_begin = firmware_begin;
        link_.hooks.firmware_write = firmware_write;
        link_.hooks.firmware_end = firmware_end;
    }
    if (own_on) {
        link_.built_count = 1;
        link_.built_device[0] = own.screen.device;
        link_.built_key[0] = own.screen.key;
        link_.hooks.screen = keep_screen;
        link_.hooks.screen_values = keep_values;
        link_.hooks.screen_histories = keep_histories;
    }
    owl_node_build(&node);
    char id[33];
    owl_id_text(link_.id, id);
    printf("owlpc %s: controller %s, chip %s\n", OWLOS_VERSION, id, chip);
    if (own_on) {
        printf("draws %s itself: %d tiles, key %08x, settings %08x\n", own.screen.device, own.screen.tile_n, (unsigned)own.screen.key,
               (unsigned)own.screen.settings_crc);
    }
    owl_link_start(&link_, now_ms());

    uint8_t datagram[2048];
    for (;;) {
        uint64_t now = now_ms();
        if ((seconds > 0 && now - born >= (uint64_t)seconds * 1000) || input_closed()) {
            break;
        }
        fd_set read_set;
        FD_ZERO(&read_set);
        FD_SET(sock, &read_set);
        struct timeval wait = { 0, 10000 };
        if (select(0, &read_set, NULL, NULL, &wait) > 0) {
            int n = recvfrom(sock, (char *)datagram, sizeof datagram, 0, NULL, NULL);
            if (n > 0 && !lose()) {
                owl_link_packet(&link_, datagram, (size_t)n, now_ms());
            }
        }
        now = now_ms();
        if (now - last_sim >= 1000) {
            last_sim = now;
            simulate(now);
        }
        owl_link_tick(&link_, now);
        draw_own(now);
    }

    const char *stage = owl_link_stage_word(&link_);
    owl_link_bye(&link_, now_ms());
    printf("summary stage=%s welcomes=%u declares=%u reports=%u pings=%u wishes=%u wirings=%u frames=%u retries=%u restarts=%d values=%d"
           " screens=%u drawn=%d firmwares=%u firmware=%s\n",
           stage, (unsigned)link_.welcomes, (unsigned)link_.declares, (unsigned)link_.reports,
           (unsigned)link_.pings, (unsigned)link_.wishes, (unsigned)link_.wirings, (unsigned)link_.frames,
           (unsigned)link_.retries, restarts, node.values.count, (unsigned)link_.screens, own_draws,
           (unsigned)link_.firmwares, running);
    closesocket(sock);
    WSACleanup();
    return 0;
}
