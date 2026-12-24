#pragma once
#include "nets.h"
#include "ui.h"

/* kept in NVS: what the screen shows (fr_cfg_t), the secrets the site sent, the touch alignment
 * and which screen start-up the board took. the secrets never go to the screen or to the log */
typedef struct {
    char ssid[33];
    char pass[65];
    char key[600];           /* the Flightradar24 API token, they are long */
} secrets_t;

int  store_load_cfg(fr_cfg_t *c);              // 1 if there was a saved one
void store_save_cfg(const fr_cfg_t *c);
void store_load_secrets(secrets_t *s);         // empty strings where nothing is saved
void store_save_secrets(const secrets_t *s);
/* the networks it remembers: the first is the one in the secrets, the others are kept here */
void store_load_nets(const secrets_t *s, nets_t *l);
void store_save_nets(const nets_t *l);
int  store_load_cal(touch_cal_t *cal);
void store_save_cal(const touch_cal_t *cal);
int  store_load_screen(void);                  // -1: never picked
void store_save_screen(int profile);
void store_load_watch(char *text, int cap);    // the watch list as typed, "" none
void store_save_watch(const char *text);
void store_load_light(light_cfg_t *c);         // what lights the LED, the defaults if none was kept
void store_save_light(const light_cfg_t *c);
void store_load_opt(scope_opt_t *o);           // the radar's options, all off if none were kept
void store_save_opt(const scope_opt_t *o);
/* counted on the site's map of boards: 0 never asked, 1 the owner allowed it, 2 not. kept by itself, so an
 * older firmware flashed back finds the rest as it left it */
int  store_load_help(void);
void store_save_help(int help);
/* the radar without its panel (its three dots): 1, or 0 with the panel. kept by itself like help */
int  store_load_bare(void);
void store_save_bare(int bare);
/* the screen's light, SET's BACKLIGHT: a step of UI_BACKLIGHTS (core/ui.h), 0 the brightest. kept by itself */
int  store_load_backlight(void);
void store_save_backlight(int step);
/* SET's NIGHT: 0 off, else the step the light goes down to while the sun is down at home. kept by itself */
int  store_load_night(void);
void store_save_night(int step);
/* SET's DIMMING, the Waveshare 7's backlight mod: 1 the light dims by PWM on GPIO 6 (config.h RADAR_BL_GPIO6), 0 off,
 * as till set. kept by itself */
int  store_load_bl_pwm(void);
void store_save_bl_pwm(int on);
/* the weather's warnings shown, 1 << WXA_* (core/weather.h), SET's ALERT rows: all of them till set. kept by itself */
int  store_load_alerts(void);
void store_save_alerts(int mask);
/* the weather's units, SET's UNITS rows (core/ui.h wx_units_t): each 0, home's country's own, till set. kept by itself */
void store_load_units(wx_units_t *w);
void store_save_units(const wx_units_t *w);
/* SET's MAP NAMES (core/ui.h NAMES_*): how bright a letter's soft edge is on the dark maps, SOFT till set. kept by itself */
int  store_load_names(void);
void store_save_names(int style);
/* SET's WEATHER FOR and LOOK FOR (core/ui.c ui_turn), minutes: the weather's turns off till set. kept by themselves */
void store_load_turns(uint8_t *wx, uint8_t *look);
void store_save_turns(int wx, int look);
/* SET's ON SCREEN (core/ui.h screen_alarm): the LED's events light the screen too. on till set */
int  store_load_screen_alarm(void);
void store_save_screen_alarm(int on);
/* where the desk's SHIPS looks (core/sea.h sea_at_t): round home till set. kept by itself */
void store_load_sea_at(sea_at_t *a);
void store_save_sea_at(const sea_at_t *a);
/* the desk's SKY: the compass direction at the top of its dome, 0..359, 0 north. kept by itself */
int  store_load_dome_up(void);
void store_save_dome_up(int up);
int  store_load_map_light(void);   /* the desk's MAP light (1) or dark (0); -1: never kept, the look says */
void store_save_map_light(int light);
int  store_load_map_ships(void);   /* and what stands on it: the planes (0, never kept too) or the ships (1) */
void store_save_map_ships(int ships);
/* how long this run has lasted, s, saved once a minute: the next start says how long the run
 * before it was, whatever ended it (a reset by the USB line or a power cut too) */
uint32_t store_load_ran(void);
void     store_save_ran(uint32_t s);
