#include "console.h"
#include <ctype.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "driver/uart.h"
#include "driver/uart_vfs.h"
#include "esp_log.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "freertos/semphr.h"
#include "freertos/idf_additions.h"
#include "esp_heap_caps.h"
#include "esp_system.h"
#include "sdkconfig.h"
#include "soc/soc_caps.h"
#include "board.h"
#define CHIP_USB (SOC_USB_SERIAL_JTAG_SUPPORTED && !NO_CHIP_USB)   // the Guition 5" uses its pins for I2C
#if CHIP_USB
#include "hal/usb_serial_jtag_ll.h"
#endif

static const char *TAG = "console";
static console_line_fn s_fn;
static SemaphoreHandle_t s_one;                        // one line at a time, whichever port it came on

typedef struct { char line[1024]; int n, drop; } line_t;   // drop: a line too long, thrown away up to its end

/* a wipe the compiler keeps, each byte through a volatile pointer (main.c's wipe says why) */
static void wipe(void *p, size_t n)
{
    volatile unsigned char *b = p;
    while (n--) *b++ = 0;
}

static void take(line_t *l, uint8_t ch)
{
    if (ch == '\r') return;
    if (ch == '\n') {
        if (l->drop) {                                 // the end of the one too long: the next line is a line again
            l->drop = 0;
            l->n = 0;
            return;
        }
        l->line[l->n] = 0;
        /* (chipguyhere) from "OWLOS " on: a reset (opening the port does one) leaves a few stray bytes in the
         * UART, and glued to the front of the first line they hid its command */
        const char *at = strstr(l->line, "OWLOS ");
        if (l->n && s_fn) {
            xSemaphoreTake(s_one, portMAX_DELAY);
            s_fn(at ? at : l->line);
            xSemaphoreGive(s_one);
        }
        /* a SET's password and key no longer stay here till a longer line comes over them (a review of 2026-12-16).
         * the UART driver's own ring is not ours to wipe */
        wipe(l->line, (size_t)l->n);
        l->n = 0;
        return;
    }
    if (l->drop) return;
    if (l->n < (int)sizeof l->line - 1) l->line[l->n++] = (char)ch;
    else {
        /* too long for anything we know: all of it goes, to its end. only the front was dropped before, and the
         * rest of the same line came in as a line of its own and was run (a review of 2026-12-12). said as an ERR:
         * the site waits for an OK or an ERR after a SET (a review of 2026-12-16) */
        wipe(l->line, (size_t)l->n);
        l->n = 0;
        l->drop = 1;
        printf("OWLOS ERR a line longer than %d bytes, not read\n", (int)sizeof l->line - 1);
    }
}

static void uart_task(void *arg)
{
    (void)arg;
    static line_t l;
    for (;;) {
        uint8_t ch;
        if (uart_read_bytes(UART_NUM_0, &ch, 1, pdMS_TO_TICKS(1000)) == 1) take(&l, ch);
    }
}

#if CHIP_USB
/* the chip's own USB (S3, C3, C5): the log already goes out there as well as on UART0, this reads
 * what comes in. on the ES3C28P it is the only USB there is, the NM-CYD-C5 has it beside its CH340.
 * no driver: it would take over the log's way out too. the chip holds the host back while its
 * 64 bytes are full, so looking every 10 ms loses nothing */
static void usb_task(void *arg)
{
    (void)arg;
    static line_t l;
    for (;;) {
        uint8_t buf[64];
        int n = usb_serial_jtag_ll_rxfifo_data_available() ? (int)usb_serial_jtag_ll_read_rxfifo(buf, sizeof buf) : 0;
        for (int i = 0; i < n; i++) take(&l, buf[i]);
        if (!n) vTaskDelay(pdMS_TO_TICKS(10));
    }
}
#endif

#if CONFIG_ESP_CONSOLE_UART && CONFIG_SPIRAM
/* esp_restart: what is still in the ring goes out first, or the last lines before a restart were lost (the review of
 * 2026-12-02). a panic is not helped: it prints through the ROM with the driver stopped, and up to the ring's 4 KB
 * written just before it can be missing from the log */
static void drain(void)
{
    uart_wait_tx_done(UART_NUM_0, pdMS_TO_TICKS(400));
}
#endif

void console_start(console_line_fn fn)
{
    s_fn = fn;
    s_one = xSemaphoreCreateMutex();
#if CHIP_USB
    xTaskCreate(usb_task, "console usb", 4096, NULL, 3, NULL);
#endif
#if CONFIG_ESP_CONSOLE_UART
    /* the receiving side, and a 4 KB ring for what goes out, which stdout now writes into: without it every
     * printf and log line waited for the UART at 115200 baud, spinning, a GET's CFG ~90 ms and the page's planes
     * (13 KB every 5 s) ~1.2 s of a core (the 2026-11-27 review). a full ring now blocks the task, it sleeps.
     * no PSRAM (the 2.8" CYD, the round C3): no ring. its 4 KB came off the heap for good, and the 2.8"'s map
     * tiles need a 16 KB block of it to come in over TLS: in a busy area they never came (2026-12-01). there the
     * task waits for the UART as up to 0.16, but asleep, the driver's: no core spins */
#if CONFIG_SPIRAM
    const int tx_ring = 4096;
#else
    const int tx_ring = 0;
#endif
    if (uart_driver_install(UART_NUM_0, 2048, tx_ring, 0, NULL, 0) != ESP_OK) {
        ESP_LOGE(TAG, "no UART driver: settings can't come from the site on UART0");
        return;
    }
    uart_vfs_dev_use_driver(UART_NUM_0);
#if CONFIG_SPIRAM
    esp_register_shutdown_handler(drain);
#endif
#if DISP_JC8012 || DISP_S3_LAYER
    /* (chipguyhere) its stack in the PSRAM: no deadline, and with XIP from PSRAM nothing runs with the cache off */
    if (xTaskCreateWithCaps(uart_task, "console", 4096, NULL, 3, NULL, MALLOC_CAP_SPIRAM) != pdPASS)
#endif
    xTaskCreate(uart_task, "console", 4096, NULL, 3, NULL);
#else
    /* the log goes to the chip's USB alone (the P4: the Tab5). UART0 was never started, and the
     * driver waiting for it to answer held the core till the watchdog bit */
    (void)uart_task;
    ESP_LOGI(TAG, "the console is the chip's USB alone");
#endif
}

// finds "key": in a flat object and leaves p after the colon
static const char *field(const char *json, const char *key)
{
    size_t kl = strlen(key);
    const char *p = json;
    while ((p = strchr(p, '"')) != NULL) {
        p++;
        if (!strncmp(p, key, kl) && p[kl] == '"') {
            p += kl + 1;
            while (*p == ' ') p++;
            if (*p != ':') continue;
            p++;
            while (*p == ' ') p++;
            return p;
        }
        while (*p && *p != '"') { if (*p == '\\' && p[1]) p++; p++; }   // skip the rest of this string
        if (*p) p++;
    }
    return NULL;
}

/* 1: found. 2: found, longer than cap, cut at the end of a letter. 0: not there, or never closed (a text cut short) */
int json_str(const char *json, const char *key, char *out, int cap)
{
    const char *p = field(json, key);
    if (!p || *p != '"') return 0;
    p++;
    int n = 0, cut = 0;
    while (*p && *p != '"') {
        char ch = *p++;
        if (ch == '\\' && *p == 'u') {                 // č: a letter written as its number, back to UTF-8
            /* up to four hex digits and no further: a text cut short after \u (Nominatim's answer is cut
             * at 2 KB) was read past its end, and a short one like \u12" took the closing quote with it */
            int k = 1;
            while (k < 5 && isxdigit((unsigned char)p[k])) k++;
            char hex[5] = { 0 };
            memcpy(hex, p + 1, (size_t)(k - 1));
            p += k;
            if (k == 1) continue;                      // \u and no number: left out
            unsigned cp = (unsigned)strtoul(hex, NULL, 16);
            /* a letter past the first 65536 comes as two (a surrogate pair, \ud83d\ude00): one letter of four bytes.
             * each half was written as a letter of its own before, six bytes that are no UTF-8. a half alone, and
             * \u0000, which would end the text there, are left out (a review of 2026-12-12) */
            if (cp >= 0xD800 && cp <= 0xDBFF && p[0] == '\\' && p[1] == 'u') {
                int k2 = 2;
                while (k2 < 6 && isxdigit((unsigned char)p[k2])) k2++;
                char lo_hex[5] = { 0 };
                memcpy(lo_hex, p + 2, (size_t)(k2 - 2));
                const unsigned lo = k2 == 6 ? (unsigned)strtoul(lo_hex, NULL, 16) : 0u;
                if (lo >= 0xDC00 && lo <= 0xDFFF) {
                    cp = 0x10000u + ((cp - 0xD800u) << 10) + (lo - 0xDC00u);
                    p += k2;
                }
            }
            if (cp == 0 || (cp >= 0xD800 && cp <= 0xDFFF)) continue;
            char u8[4];
            int len = cp < 0x80 ? 1 : cp < 0x800 ? 2 : cp < 0x10000 ? 3 : 4;
            if (len == 1) u8[0] = (char)cp;
            else if (len == 2) { u8[0] = (char)(0xC0 | cp >> 6); u8[1] = (char)(0x80 | (cp & 63)); }
            else if (len == 3) { u8[0] = (char)(0xE0 | cp >> 12); u8[1] = (char)(0x80 | (cp >> 6 & 63)); u8[2] = (char)(0x80 | (cp & 63)); }
            else {
                u8[0] = (char)(0xF0 | cp >> 18); u8[1] = (char)(0x80 | (cp >> 12 & 63));
                u8[2] = (char)(0x80 | (cp >> 6 & 63)); u8[3] = (char)(0x80 | (cp & 63));
            }
            /* and nothing after one that did not fit: a shorter letter that fitted after it left a hole */
            if (!cut && n + len < cap) { memcpy(out + n, u8, (size_t)len); n += len; }
            else cut = 1;
            continue;
        }
        if (ch == '\\' && *p) {
            ch = *p++;
            if (ch == 'n') ch = '\n';
            else if (ch == 't') ch = '\t';
            else if (ch == 'r') ch = '\r';                 // as JSON.stringify writes them: a network's name may hold
            else if (ch == 'b') ch = '\b';                 // any byte, and these came as the letters r, b and f
            else if (ch == 'f') ch = '\f';
        }
        if (!cut && n < cap - 1) out[n++] = ch;
        else cut = 1;
    }
    /* no closing quote: a text cut short is not a value. it was taken as it came, a password cut short in a SET too
     * (a review of 2026-12-16) */
    if (*p != '"') {
        out[0] = 0;
        return 0;
    }
    /* cut where a letter of two to four bytes falls: none of it, not its first bytes. a network's name 33 bytes
     * long ended in half a letter (a review of 2026-12-16) */
    if (cut) {
        int i = n;
        while (i > 0 && ((unsigned char)out[i - 1] & 0xC0) == 0x80) i--;   // back over the bytes that go on a letter
        if (i > 0 && ((unsigned char)out[i - 1] & 0x80)) {                    // its first byte says how long it is
            const unsigned lead = (unsigned char)out[i - 1];
            const int len = lead >= 0xF0 ? 4 : lead >= 0xE0 ? 3 : lead >= 0xC0 ? 2 : 1;
            if (n - (i - 1) < len) n = i - 1;
        }
    }
    out[n] = 0;
    return cut ? 2 : 1;
}

int json_num(const char *json, const char *key, double *out)
{
    const char *p = field(json, key);
    if (!p || (*p != '-' && (*p < '0' || *p > '9'))) return 0;
    char *end;
    *out = strtod(p, &end);
    /* a number, and in tens: "-" alone read as 0 and took the home to the equator, and strtod reads 0x10 as 16
     * (a review of 2026-12-12) */
    if (end == p) return 0;
    for (const char *q = p; q < end; q++) if (*q == 'x' || *q == 'X') return 0;
    return isfinite(*out);                             // not -nan or -inf: a NaN home passed every range check and was kept
}

/* the whole of an object: every string and bracket closed, nothing but spaces after the last one. the reader above
 * takes a field wherever it stands, so a SET cut short was run as if whole (a review of 2026-12-16) */
int json_whole(const char *json)
{
    const char *p = json;
    while (*p == ' ') p++;
    if (*p != '{') return 0;
    int depth = 0;
    for (; *p; p++) {
        if (*p == '"') {                               // a string, to its closing quote, past \" and \\ in it
            p++;
            while (*p && *p != '"') { if (*p == '\\' && p[1]) p++; p++; }
            if (!*p) return 0;
        } else if (*p == '{' || *p == '[') {
            depth++;
        } else if ((*p == '}' || *p == ']') && --depth == 0) {
            p++;
            while (*p == ' ') p++;
            return *p == 0;
        }
    }
    return 0;
}
