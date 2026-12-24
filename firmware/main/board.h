// What the firmware's parts say to each other. main.c's owl task owns the link (owl_proto), the devices
// and the displays, and does everything in turn: no locks. The console's task only reads `status` and
// hands over a new setup line or WiFi; the WiFi's events run in ESP-IDF's own task.
#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#include "owl_link.h"
#include "owl_node.h"
#include "owl_proto.h"

/* store.c - what a board keeps across a restart, in NVS (namespace "owlos") */
bool store_init(void);
uint32_t store_next_boot(void);                          // one more at every start, kept
bool store_setup_get(owl_setup *s);
bool store_setup_set(const owl_setup *s);
bool store_wifi_get(char ssid[33], char pass[65]);
bool store_wifi_set(const char *ssid, const char *pass);
size_t store_wiring_get(uint8_t *buf, size_t cap);       // its length; 0: none kept
bool store_wiring_set(const uint8_t *bytes, size_t len);
size_t store_screen_get(int screen, uint8_t *buf, size_t cap);  // the settings of a built screen; 0: none kept
bool store_screen_set(int screen, const uint8_t *bytes, size_t len);
bool store_signer_get(uint8_t signer[OWL_SIGNER]);       // whose firmware it takes over the air; false: none kept
bool store_signer_set(const uint8_t signer[OWL_SIGNER]);
void store_forget(void);                                 // the setup line, the WiFi, the signer and the wiring

/* net.c - the WiFi as a station, and one UDP socket to the server */
void net_start(void);
void net_wifi_apply(void);                               // after store_wifi_set: joins that network
bool net_wifi_up(void);
const char *net_wifi_words(void);                        // "connected", "joining", "wrong_password", "not_found", "no_wifi"
void net_server(const char *host, uint16_t port);        // where the link goes; the name is looked up in the background
bool net_ready(void);                                    // the WiFi is up and the server's address known
void net_send(const uint8_t *packet, size_t len);
int net_receive(uint8_t *buf, size_t cap, int wait_ms);  // a datagram from the server; 0 when none came in time
void net_health(owl_health *h);                          // the WiFi's part of a PING
void net_ip(char out[16]);
void net_look_again(void);                               // the link lost the server: its name is looked up again

/* console.c - lines over the USB cable: OWLOS HELLO, SET, GET, FORGET, RESTART */
void console_start(void);

/* main.c - what the owl task shows the console, and what the console hands it */
typedef struct {
    volatile uint8_t stage;                              // owl_stage
    volatile uint8_t error;                              // the server's last ERROR code, 0: none
    volatile uint8_t devices;
    volatile bool setup;                                 // a setup line is kept
    char id[33];
    char host[254];                                      // as long as a setup line's host can be
    volatile uint16_t port;
} owl_status;
extern owl_status status;
const char *board_chip(void);                            // "esp32s3", as the catalog names chips
const char *board_mac(void);                             // "aabbccddeeff", the WiFi station's, as READY says it
void owl_setup_changed(void);                            // a new setup line or signer is kept: the link starts again with it

/* devices.c - the wiring's sensors and actuators */
void devices_start(owl_node *n);
void devices_stop(owl_node *n);
void devices_tick(owl_node *n, uint64_t now, bool online);      // online: in a session with the server
void devices_wish(owl_node *n, int value);
int32_t devices_age(int device, uint64_t now);           // seconds since its last reading; -1 none yet; 0 one that reads nothing

/* devices.c - the PWM (LEDC) channels: a timer per frequency, shared; the displays' backlights take theirs too */
int pwm_take(int gpio, int hz, int bits, bool invert);  // its channel; -1 when none is left or the pin cannot
void pwm_duty(int channel, uint32_t duty);               // 0 .. 2^bits
void pwm_give(int channel, int gpio);

/* screens.c - the wiring's displays: the server draws, a display shows its frames as they come */
void screens_start(owl_node *n);
void screens_stop(void);
bool screens_frame_begin(owl_node *n, uint8_t device, uint32_t *pixels);
void screens_frame_pixels(uint8_t device, const uint16_t *px, size_t n);
void screens_frame_end(uint8_t device, bool kept);
void screens_brightness(int device, int level);         // 0..100

/* the screens this firmware draws itself (built.c): none in a firmware built without them */
void built_start(owl_link *l);                          // before the link starts: HELLO names them
void built_wiring(owl_node *n, owl_link *l);            // after screens_start: their displays draw themselves
uint8_t built_settings(uint8_t device, const uint8_t *bytes, size_t len);   // the link's screen hook
uint8_t built_values(const owl_link *l, uint8_t device, const uint8_t *bytes, size_t len, uint64_t now);   // its values hook
uint8_t built_histories(uint8_t device, const uint8_t *bytes, size_t len);  // its histories hook
void built_frame(uint8_t device);                       // a frame from the server came: it draws that display
void built_tick(owl_node *n, const owl_link *l, uint64_t now);
