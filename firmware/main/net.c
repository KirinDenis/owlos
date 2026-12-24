// The board's way to its server: the WiFi as a station and one UDP socket. A lost network is joined again
// every 2 s for ever - never a restart for the network's sake (the skills' esp32-runtime). The server's name
// is looked up by a task of its own, so a slow DNS never holds the owl task and its watchdog.
#include <stdio.h>
#include <string.h>

#include "board.h"
#include "esp_event.h"
#include "esp_log.h"
#include "esp_netif.h"
#include "esp_timer.h"
#include "esp_wifi.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "lwip/netdb.h"
#include "lwip/sockets.h"

static const char *TAG = "net";

typedef enum { WHY_NONE, WHY_JOINING, WHY_PASSWORD, WHY_NOT_FOUND, WHY_NO_WIFI } why_t;

static volatile bool s_up;
static volatile why_t s_why = WHY_NO_WIFI;
static volatile bool s_have_ssid;
static uint8_t s_ip[4];
static char s_ip_text[16];

static int s_sock = -1;
static portMUX_TYPE s_mux = portMUX_INITIALIZER_UNLOCKED;
static struct sockaddr_in s_server;          // written by the lookup task, copied under s_mux
static volatile bool s_have_server;
static char s_host[254];
static uint16_t s_port;
static volatile bool s_look_again;

/* the network kept in NVS, as the station's config; false when none is kept */
static bool apply(void)
{
    char ssid[33];
    char pass[65];
    bool have = store_wifi_get(ssid, pass);
    wifi_config_t wc;
    memset(&wc, 0, sizeof wc);
    memcpy(wc.sta.ssid, ssid, strnlen(ssid, sizeof wc.sta.ssid));      // a whole 32-byte name kept
    memcpy(wc.sta.password, pass, strnlen(pass, sizeof wc.sta.password));
    wc.sta.threshold.authmode = pass[0] ? WIFI_AUTH_WPA2_PSK : WIFI_AUTH_OPEN;
    wc.sta.scan_method = WIFI_ALL_CHANNEL_SCAN;
    wc.sta.sort_method = WIFI_CONNECT_AP_BY_SIGNAL;
    memset(pass, 0, sizeof pass);
    esp_wifi_set_config(WIFI_IF_STA, &wc);
    memset(&wc, 0, sizeof wc);
    s_have_ssid = have;
    s_why = have ? WHY_JOINING : WHY_NO_WIFI;
    return have;
}

static void on_event(void *arg, esp_event_base_t base, int32_t id, void *data)
{
    (void)arg;
    if (base == WIFI_EVENT && id == WIFI_EVENT_STA_START) {
        if (s_have_ssid) {
            esp_wifi_connect();
        }
    } else if (base == WIFI_EVENT && id == WIFI_EVENT_STA_DISCONNECTED) {
        const wifi_event_sta_disconnected_t *d = data;
        int reason = d != NULL ? d->reason : -1;
        s_up = false;
        s_ip_text[0] = 0;
        if (reason == WIFI_REASON_AUTH_FAIL || reason == WIFI_REASON_4WAY_HANDSHAKE_TIMEOUT || reason == WIFI_REASON_HANDSHAKE_TIMEOUT) {
            s_why = WHY_PASSWORD;
        } else if (reason != WIFI_REASON_ASSOC_LEAVE) {
            s_why = WHY_NOT_FOUND;
        }
        ESP_LOGW(TAG, "WiFi lost (reason %d), trying again", reason);
        vTaskDelay(pdMS_TO_TICKS(2000));    // the event task waits: the router gets a breath
        if (s_have_ssid) {
            esp_wifi_connect();
        }
    } else if (base == IP_EVENT && id == IP_EVENT_STA_GOT_IP) {
        const ip_event_got_ip_t *e = data;
        uint32_t a = e->ip_info.ip.addr;     // network order: the first byte is the address's first number
        s_ip[0] = (uint8_t)a;
        s_ip[1] = (uint8_t)(a >> 8);
        s_ip[2] = (uint8_t)(a >> 16);
        s_ip[3] = (uint8_t)(a >> 24);
        snprintf(s_ip_text, sizeof s_ip_text, IPSTR, IP2STR(&e->ip_info.ip));
        s_up = true;
        s_why = WHY_NONE;
        s_look_again = true;
        ESP_LOGI(TAG, "WiFi connected, address %s", s_ip_text);
    }
}

/* the server's name to its address: at the WiFi's start, when asked, and every 10 minutes */
static void lookup_task(void *arg)
{
    (void)arg;
    int64_t looked = 0;
    for (;;) {
        bool due = s_look_again || !s_have_server || esp_timer_get_time() - looked > 600LL * 1000000;
        if (s_up && s_port != 0 && due) {
            char host[254];
            uint16_t port;
            portENTER_CRITICAL(&s_mux);
            memcpy(host, s_host, sizeof host);
            port = s_port;
            portEXIT_CRITICAL(&s_mux);
            s_look_again = false;
            looked = esp_timer_get_time();
            struct addrinfo hints;
            memset(&hints, 0, sizeof hints);
            hints.ai_family = AF_INET;
            hints.ai_socktype = SOCK_DGRAM;
            char service[8];
            snprintf(service, sizeof service, "%u", (unsigned)port);
            struct addrinfo *found = NULL;
            int e = getaddrinfo(host, service, &hints, &found);
            if (e == 0 && found != NULL) {
                portENTER_CRITICAL(&s_mux);
                memcpy(&s_server, found->ai_addr, sizeof s_server);
                s_have_server = true;
                portEXIT_CRITICAL(&s_mux);
                freeaddrinfo(found);
            } else {
                ESP_LOGW(TAG, "the server's name does not resolve (%d), trying again in 5 s", e);
                vTaskDelay(pdMS_TO_TICKS(5000));
            }
        }
        vTaskDelay(pdMS_TO_TICKS(200));
    }
}

void net_start(void)
{
    ESP_ERROR_CHECK(esp_netif_init());
    ESP_ERROR_CHECK(esp_event_loop_create_default());
    esp_netif_create_default_wifi_sta();
    wifi_init_config_t cfg = WIFI_INIT_CONFIG_DEFAULT();
    ESP_ERROR_CHECK(esp_wifi_init(&cfg));
    ESP_ERROR_CHECK(esp_event_handler_register(WIFI_EVENT, ESP_EVENT_ANY_ID, on_event, NULL));
    ESP_ERROR_CHECK(esp_event_handler_register(IP_EVENT, IP_EVENT_STA_GOT_IP, on_event, NULL));
    ESP_ERROR_CHECK(esp_wifi_set_storage(WIFI_STORAGE_RAM));    // the network lives in our NVS keys, not the driver's
    ESP_ERROR_CHECK(esp_wifi_set_mode(WIFI_MODE_STA));
    apply();
    ESP_ERROR_CHECK(esp_wifi_start());                            // started even with no network: the console gives one

    s_sock = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
    struct sockaddr_in any;
    memset(&any, 0, sizeof any);
    any.sin_family = AF_INET;
    any.sin_addr.s_addr = htonl(INADDR_ANY);
    any.sin_port = 0;
    bind(s_sock, (struct sockaddr *)&any, sizeof any);
    xTaskCreate(lookup_task, "lookup", 4096, NULL, 3, NULL);
}

void net_wifi_apply(void)
{
    bool had = s_have_ssid;
    if (!apply()) {
        esp_wifi_disconnect();
        return;
    }
    if (had) {
        esp_wifi_disconnect();              // the event joins the new one, 2 s on
    } else {
        esp_wifi_connect();
    }
}

bool net_wifi_up(void)
{
    return s_up;
}

const char *net_wifi_words(void)
{
    switch (s_why) {
    case WHY_NONE:
        return s_up ? "connected" : "joining";
    case WHY_JOINING:
        return "joining";
    case WHY_PASSWORD:
        return "wrong_password";
    case WHY_NOT_FOUND:
        return "not_found";
    default:
        return "no_wifi";
    }
}

void net_server(const char *host, uint16_t port)
{
    portENTER_CRITICAL(&s_mux);
    strncpy(s_host, host, sizeof s_host - 1);
    s_host[sizeof s_host - 1] = 0;
    s_port = port;
    s_have_server = false;
    portEXIT_CRITICAL(&s_mux);
    s_look_again = true;
}

void net_look_again(void)
{
    s_look_again = true;
}

bool net_ready(void)
{
    return s_up && s_have_server && s_sock >= 0;
}

static struct sockaddr_in server_now(void)
{
    struct sockaddr_in a;
    portENTER_CRITICAL(&s_mux);
    a = s_server;
    portEXIT_CRITICAL(&s_mux);
    return a;
}

void net_send(const uint8_t *packet, size_t len)
{
    if (!net_ready()) {
        return;                             // the link sends again on its own clock
    }
    struct sockaddr_in to = server_now();
    sendto(s_sock, packet, len, 0, (struct sockaddr *)&to, sizeof to);
}

int net_receive(uint8_t *buf, size_t cap, int wait_ms)
{
    if (s_sock < 0) {
        vTaskDelay(pdMS_TO_TICKS(wait_ms));
        return 0;
    }
    fd_set read_set;
    FD_ZERO(&read_set);
    FD_SET(s_sock, &read_set);
    struct timeval wait = { .tv_sec = 0, .tv_usec = wait_ms * 1000 };
    if (select(s_sock + 1, &read_set, NULL, NULL, &wait) <= 0) {
        return 0;
    }
    struct sockaddr_in from;
    socklen_t from_len = sizeof from;
    int n = recvfrom(s_sock, buf, cap, 0, (struct sockaddr *)&from, &from_len);
    struct sockaddr_in server = server_now();
    if (n <= 0 || from.sin_addr.s_addr != server.sin_addr.s_addr || from.sin_port != server.sin_port) {
        return 0;                           // only the server's datagrams: a stranger's are not even opened
    }
    return n;
}

void net_health(owl_health *h)
{
    h->rssi = 0;
    h->channel = 0;
    memset(h->ip, 0, sizeof h->ip);
    h->ssid[0] = 0;
    memset(h->bssid, 0, sizeof h->bssid);
    wifi_ap_record_t ap;
    if (s_up && esp_wifi_sta_get_ap_info(&ap) == ESP_OK) {
        h->rssi = ap.rssi;
        h->channel = ap.primary;
        memcpy(h->ssid, ap.ssid, 32);
        h->ssid[32] = 0;
        memcpy(h->bssid, ap.bssid, 6);
        memcpy(h->ip, s_ip, 4);
    }
}

void net_ip(char out[16])
{
    memcpy(out, s_ip_text, 16);
}
