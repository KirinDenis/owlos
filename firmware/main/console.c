// The USB cable's console: lines a page sends to the board (the panel's "Set it up over USB"), in the
// OWLOS family's words (the skills' esp32-flash-and-settings, usb-console):
//
//   page   OWLOS HELLO
//   board  OWLOS READY owlos <version> <chip> <mac>        at power on too
//   page   OWLOS SET {"ssid":"..","pass":"..","line":"owl1 <host> <port> <id> <secret>","signer":".."}   any of them
//   board  OWLOS OK                                         or OWLOS ERR <why>
//   page   OWLOS GET
//   board  OWLOS CFG {"firmware":"owlos",..}                never a password, never the secret
//   page   OWLOS FORGET | OWLOS RESTART                    OWLOS OK, then the board restarts
//
// Lines come on UART0 (a board's USB chip, CH340 or CP210x) and, where the chip has it, on its own USB.
// A line is wiped once read: a password never stays in a buffer.
#include <stdio.h>
#include <string.h>

#include "board.h"
#include "build_id.h"
#include "esp_log.h"
#include "esp_system.h"
#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "freertos/task.h"
#include "sdkconfig.h"
#include "soc/soc_caps.h"

#if CONFIG_ESP_CONSOLE_UART
#include "driver/uart.h"
#endif
#if SOC_USB_SERIAL_JTAG_SUPPORTED
#include "hal/usb_serial_jtag_ll.h"
#endif

static const char *TAG = "console";
static SemaphoreHandle_t s_one;              // one line handled at a time, whichever port it came on

typedef struct {
    char line[1024];
    int n;
    bool drop;                               // a line too long: thrown away up to its end
} line_t;

static void wipe(void *p, size_t n)
{
    volatile uint8_t *b = p;
    while (n--) {
        *b++ = 0;
    }
}

/* -- a flat JSON object's strings: {"key":"value",...}; numbers, true, false and null are passed over ----- */

static const char *skip_space(const char *p)
{
    while (*p == ' ' || *p == '\t') {
        p++;
    }
    return p;
}

static int hex_digit(char c)
{
    if (c >= '0' && c <= '9') {
        return c - '0';
    }
    if (c >= 'a' && c <= 'f') {
        return c - 'a' + 10;
    }
    if (c >= 'A' && c <= 'F') {
        return c - 'A' + 10;
    }
    return -1;
}

/* a JSON string at p (its opening quote) into out, UTF-8; the place after its closing quote, NULL when it does not read */
static const char *read_string(const char *p, char *out, size_t cap)
{
    size_t n = 0;
    if (*p != '"') {
        return NULL;
    }
    p++;
    while (*p != '"') {
        unsigned c = (unsigned char)*p;
        bool code_point = false;             // a \u escape: c is a character's number, not a byte
        if (c == 0 || c < 0x20) {
            return NULL;
        }
        if (c == '\\') {
            p++;
            switch (*p) {
            case '"': c = '"'; break;
            case '\\': c = '\\'; break;
            case '/': c = '/'; break;
            case 'b': c = '\b'; break;
            case 'f': c = '\f'; break;
            case 'n': c = '\n'; break;
            case 'r': c = '\r'; break;
            case 't': c = '\t'; break;
            case 'u': {
                c = 0;
                for (int i = 1; i <= 4; i++) {                    // four hex digits, and no further
                    int d = hex_digit(p[i]);
                    if (d < 0) {
                        return NULL;
                    }
                    c = c * 16 + (unsigned)d;
                }
                p += 4;
                code_point = true;
                break;
            }
            default:
                return NULL;
            }
        }
        /* a byte as it came is copied as it is; a \u escape's character goes as UTF-8 */
        uint8_t bytes[3];
        int k;
        if (!code_point || c < 0x80) {
            bytes[0] = (uint8_t)c;
            k = 1;
        } else if (c < 0x800) {
            bytes[0] = (uint8_t)(0xC0 | (c >> 6));
            bytes[1] = (uint8_t)(0x80 | (c & 0x3F));
            k = 2;
        } else {
            bytes[0] = (uint8_t)(0xE0 | (c >> 12));
            bytes[1] = (uint8_t)(0x80 | ((c >> 6) & 0x3F));
            bytes[2] = (uint8_t)(0x80 | (c & 0x3F));
            k = 3;
        }
        if (n + (size_t)k >= cap) {
            return NULL;
        }
        memcpy(out + n, bytes, (size_t)k);
        n += (size_t)k;
        p++;
    }
    out[n] = 0;
    return p + 1;
}

/* the object's string of that key: 1, 0 when it has none, -1 when the object does not read */
static int json_field(const char *json, const char *key, char *out, size_t cap)
{
    char name[32];
    char scratch[400];
    const char *p = skip_space(json);
    if (*p != '{') {
        return -1;
    }
    p = skip_space(p + 1);
    if (*p == '}') {
        return 0;
    }
    for (;;) {
        p = read_string(p, name, sizeof name);
        if (p == NULL) {
            return -1;
        }
        p = skip_space(p);
        if (*p != ':') {
            return -1;
        }
        p = skip_space(p + 1);
        bool wanted = strcmp(name, key) == 0;
        if (*p == '"') {
            p = read_string(p, wanted ? out : scratch, wanted ? cap : sizeof scratch);
            if (p == NULL) {
                return -1;
            }
            if (wanted) {
                wipe(scratch, sizeof scratch);
                return 1;
            }
        } else {
            while (*p != 0 && *p != ',' && *p != '}') {           // a number, true, false or null
                p++;
            }
        }
        p = skip_space(p);
        if (*p == '}') {
            wipe(scratch, sizeof scratch);
            return 0;
        }
        if (*p != ',') {
            return -1;
        }
        p = skip_space(p + 1);
    }
}

/* text into a JSON string's insides, quotes and controls escaped */
static void json_escaped(char *out, size_t cap, const char *text)
{
    size_t n = 0;
    for (const unsigned char *c = (const unsigned char *)text; *c != 0 && n + 7 < cap; c++) {
        if (*c == '"' || *c == '\\') {
            out[n++] = '\\';
            out[n++] = (char)*c;
        } else if (*c < 0x20) {
            n += (size_t)snprintf(out + n, cap - n, "\\u%04x", *c);
        } else {
            out[n++] = (char)*c;
        }
    }
    out[n] = 0;
}

/* -- the lines ---------------------------------------------------------------------------------------- */

static void say_ready(void)
{
    printf("OWLOS READY owlos %s %s %s\n", OWL_FIRMWARE, board_chip(), board_mac());
}

static void say_cfg(void)
{
    char ssid[33];
    char pass[65];
    char ssid_json[200];
    char host_json[300];
    char ip[16];
    bool have = store_wifi_get(ssid, pass);
    wipe(pass, sizeof pass);
    json_escaped(ssid_json, sizeof ssid_json, have ? ssid : "");
    json_escaped(host_json, sizeof host_json, status.host);
    net_ip(ip);
    static const char *stages[] = { "off", "hello", "online", "wait" };
    uint8_t signer[OWL_SIGNER];
    char signer_text[23] = "";
    if (store_signer_get(signer)) {
        owl_signer_text(signer, signer_text);
    }
    printf("OWLOS CFG {\"firmware\":\"owlos\",\"version\":\"%s\",\"chip\":\"%s\",\"mac\":\"%s\",\"ssid\":\"%s\","
           "\"wifi\":\"%s\",\"ip\":\"%s\",\"setup\":%s,\"server\":\"%s\",\"port\":%u,\"id\":\"%s\",\"stage\":\"%s\","
           "\"error\":%u,\"devices\":%u,\"signer\":\"%s\"}\n",
           OWL_FIRMWARE, board_chip(), board_mac(), ssid_json, net_wifi_words(), ip, status.setup ? "true" : "false",
           host_json, (unsigned)status.port, status.id, status.stage < 4 ? stages[status.stage] : "?",
           (unsigned)status.error, (unsigned)status.devices, signer_text);
}

static void set(const char *json)
{
    char ssid[33];
    char pass[65];
    char line[400];
    char signer_text[32];
    int has_ssid = json_field(json, "ssid", ssid, sizeof ssid);
    int has_pass = json_field(json, "pass", pass, sizeof pass);
    int has_line = json_field(json, "line", line, sizeof line);
    int has_signer = json_field(json, "signer", signer_text, sizeof signer_text);
    owl_setup setup;
    uint8_t signer[OWL_SIGNER];
    if (has_ssid < 0 || has_pass < 0 || has_line < 0 || has_signer < 0) {
        printf("OWLOS ERR the settings do not read, send them again\n");
    } else if (has_ssid == 0 && has_line == 0 && has_signer == 0) {
        printf("OWLOS ERR nothing to set: ssid, line or signer\n");
    } else if (has_ssid == 1 && ssid[0] == 0) {
        printf("OWLOS ERR the WiFi has no name\n");
    } else if (has_line == 1 && !owl_setup_parse(line, &setup)) {
        printf("OWLOS ERR the setup line does not read: copy it again from the panel\n");
    } else if (has_signer == 1 && !owl_signer_parse(signer_text, signer)) {
        printf("OWLOS ERR the signer does not read\n");
    } else {
        bool ok = true;
        if (has_ssid == 1) {
            ok = store_wifi_set(ssid, has_pass == 1 ? pass : "");
            if (ok) {
                net_wifi_apply();
                ESP_LOGI(TAG, "WiFi set: %s", ssid);   // the network's name, never its password
            }
        }
        if (ok && has_signer == 1) {
            // whose firmware it takes over the air (docs/PROTOCOL.md 12): only ever from this cable
            ok = store_signer_set(signer);
            if (ok) {
                ESP_LOGI(TAG, "signer set: %s", signer_text);
            }
        }
        if (ok && has_line == 1) {
            ok = store_setup_set(&setup);
        }
        if (ok && (has_line == 1 || has_signer == 1)) {
            owl_setup_changed();
        }
        if (ok) {
            printf("OWLOS OK\n");
        } else {
            printf("OWLOS ERR the board could not keep it\n");
        }
    }
    wipe(&setup, sizeof setup);
    wipe(pass, sizeof pass);
    wipe(line, sizeof line);
}

static void handle(const char *line)
{
    if (strcmp(line, "OWLOS HELLO") == 0) {
        say_ready();
    } else if (strcmp(line, "OWLOS GET") == 0) {
        say_cfg();
    } else if (strncmp(line, "OWLOS SET ", 10) == 0) {
        set(line + 10);
    } else if (strcmp(line, "OWLOS FORGET") == 0) {
        store_forget();
        printf("OWLOS OK\n");
        vTaskDelay(pdMS_TO_TICKS(300));
        esp_restart();
    } else if (strcmp(line, "OWLOS RESTART") == 0) {
        printf("OWLOS OK\n");
        vTaskDelay(pdMS_TO_TICKS(300));
        esp_restart();
    } else if (strncmp(line, "OWLOS ", 6) == 0) {
        printf("OWLOS ERR no such command\n");
    }
}

static void take(line_t *l, uint8_t ch)
{
    if (ch == '\r') {
        return;
    }
    if (ch == '\n') {
        if (l->drop) {
            l->drop = false;
            l->n = 0;
            return;
        }
        l->line[l->n] = 0;
        const char *at = strstr(l->line, "OWLOS ");          // bytes of the restart glued to its front
        if (at != NULL) {
            xSemaphoreTake(s_one, portMAX_DELAY);
            handle(at);
            xSemaphoreGive(s_one);
        }
        wipe(l->line, (size_t)l->n);
        l->n = 0;
        return;
    }
    if (l->drop) {
        return;
    }
    if (l->n < (int)sizeof l->line - 1) {
        l->line[l->n++] = (char)ch;
    } else {
        wipe(l->line, (size_t)l->n);
        l->n = 0;
        l->drop = true;
        printf("OWLOS ERR a line longer than %d bytes, not read\n", (int)sizeof l->line - 1);
    }
}

#if CONFIG_ESP_CONSOLE_UART
static void uart_task(void *arg)
{
    (void)arg;
    static line_t l;
    for (;;) {
        uint8_t ch;
        if (uart_read_bytes(UART_NUM_0, &ch, 1, pdMS_TO_TICKS(1000)) == 1) {
            take(&l, ch);
        }
    }
}
#endif

#if SOC_USB_SERIAL_JTAG_SUPPORTED
/* the chip's own USB, read with no driver: a driver would take the log's way out too. The chip holds the
   host back while its 64 bytes are full, so looking every 10 ms loses nothing. */
static void usb_task(void *arg)
{
    (void)arg;
    static line_t l;
    for (;;) {
        uint8_t buf[64];
        int n = usb_serial_jtag_ll_rxfifo_data_available() ? (int)usb_serial_jtag_ll_read_rxfifo(buf, sizeof buf) : 0;
        for (int i = 0; i < n; i++) {
            take(&l, buf[i]);
        }
        if (n == 0) {
            vTaskDelay(pdMS_TO_TICKS(10));
        }
    }
}
#endif

void console_start(void)
{
    s_one = xSemaphoreCreateMutex();
#if CONFIG_ESP_CONSOLE_UART
    if (uart_driver_install(UART_NUM_0, 2048, 0, 0, NULL, 0) == ESP_OK) {   // reading only: the log keeps its way out
        xTaskCreate(uart_task, "console", 6144, NULL, 5, NULL);
    } else {
        ESP_LOGE(TAG, "UART0 could not be read: no console on it");
    }
#endif
#if SOC_USB_SERIAL_JTAG_SUPPORTED
    xTaskCreate(usb_task, "usb", 6144, NULL, 5, NULL);
#endif
    say_ready();                                  // a promise: everything a SET needs runs already
}
