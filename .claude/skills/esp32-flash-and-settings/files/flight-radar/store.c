#include "store.h"
#include <math.h>
#include <stddef.h>
#include <string.h>
#include "esp_log.h"
#include "nvs.h"

#define NS "flight"        // nvs namespace

static const char *TAG = "store";

/* the write made, kept by the commit, the handle closed. one refused (the partition full, a flash error) was not
 * seen before: the setting held until the next start and was gone then. now the log says so (a review of 2026-12-12) */
static void kept(nvs_handle_t h, esp_err_t set, const char *what)
{
    const esp_err_t e = set == ESP_OK ? nvs_commit(h) : set;
    if (e != ESP_OK) ESP_LOGW(TAG, "%s not kept in the flash: %s", what, esp_err_to_name(e));
    nvs_close(h);
}

static int load_blob(const char *ns, const char *key, void *p, size_t len)
{
    nvs_handle_t h;
    if (nvs_open(ns, NVS_READONLY, &h) != ESP_OK) return 0;
    size_t got = len;
    esp_err_t e = nvs_get_blob(h, key, p, &got);
    nvs_close(h);
    return e == ESP_OK && got == len;
}

static void save_blob(const char *key, const void *p, size_t len)
{
    nvs_handle_t h;
    if (nvs_open(NS, NVS_READWRITE, &h) != ESP_OK) return;
    kept(h, nvs_set_blob(h, key, p, len), key);
}

static void load_str(nvs_handle_t h, const char *key, char *out, size_t cap)
{
    size_t len = cap;
    if (nvs_get_str(h, key, out, &len) != ESP_OK) out[0] = 0;
}

/* the settings as version 2 kept them, before the looks, the map and the country. a board
 * that ran it keeps its home, range and colours */
typedef struct {
    uint16_t version;
    uint8_t  source, server, dist_unit, alt_unit, flip, theme, labels;
    int16_t  up;
    float    lat, lon;
    char     place[20];
    float    range;
} cfg_v2_t;

int store_load_cfg(fr_cfg_t *c)
{
    fr_cfg_t t;
    if (load_blob(NS, "cfg", &t, sizeof t) && t.version == FR_CFG_VERSION) {
        *c = t;
        return 1;
    }
    /* version 3 is this one up to `ground`: its 100 bytes are read over the defaults, and a board
     * that ran it keeps all of its settings */
    _Static_assert(offsetof(fr_cfg_t, ground) == 100, "version 3 settings are the first 100 bytes");
    fr_cfg_defaults(&t);
    if (load_blob(NS, "cfg", &t, offsetof(fr_cfg_t, ground)) && t.version == 3) {
        t.version = FR_CFG_VERSION;
        *c = t;
        return 1;
    }
    cfg_v2_t o;
    if (!load_blob(NS, "cfg", &o, sizeof o) || o.version != 2) return 0;
    fr_cfg_defaults(c);
    c->source = o.source;
    c->server = o.server;
    c->dist_unit = o.dist_unit;
    c->alt_unit = o.alt_unit;
    c->flip = o.flip;
    c->theme = o.theme;
    c->labels = o.labels;
    c->up = o.up;
    c->lat = o.lat;
    c->lon = o.lon;
    memcpy(c->place, o.place, sizeof o.place);
    c->place[sizeof o.place - 1] = 0;
    c->country[0] = 0;                                   // the board asks OSM for it
    c->range = o.range;
    return 1;
}

void store_save_cfg(const fr_cfg_t *c) { save_blob("cfg", c, sizeof *c); }

void store_load_secrets(secrets_t *s)
{
    memset(s, 0, sizeof *s);
    nvs_handle_t h;
    if (nvs_open(NS, NVS_READONLY, &h) != ESP_OK) return;
    load_str(h, "ssid", s->ssid, sizeof s->ssid);
    load_str(h, "pass", s->pass, sizeof s->pass);
    load_str(h, "key", s->key, sizeof s->key);
    nvs_close(h);
}

void store_save_secrets(const secrets_t *s)
{
    nvs_handle_t h;
    if (nvs_open(NS, NVS_READWRITE, &h) != ESP_OK) return;
    esp_err_t e = nvs_set_str(h, "ssid", s->ssid);
    if (e == ESP_OK) e = nvs_set_str(h, "pass", s->pass);
    if (e == ESP_OK) e = nvs_set_str(h, "key", s->key);
    kept(h, e, "the WiFi and the key");                // their names only: what they hold never goes to the log
}

/* the first network stays in "ssid" and "pass", where every version looks for it: a board that
 * goes back to an older one keeps its WiFi. the others are one blob, the empty places in it too */
void store_load_nets(const secrets_t *s, nets_t *l)
{
    memset(l, 0, sizeof *l);
    if (!s->ssid[0]) return;
    memcpy(l->n[0].ssid, s->ssid, sizeof l->n[0].ssid);
    memcpy(l->n[0].pass, s->pass, sizeof l->n[0].pass);
    load_blob(NS, "nets", &l->n[1], sizeof l->n - sizeof l->n[0]);
    l->count = 1;
    while (l->count < NETS_KEPT && l->n[l->count].ssid[0]) l->count++;
}

void store_save_nets(const nets_t *l) { save_blob("nets", &l->n[1], sizeof l->n - sizeof l->n[0]); }

/* a board that ran the WiFi radar or the thermostat already knows its touch: same chip, same
 * panel. so without an alignment of its own it takes theirs */
int store_load_cal(touch_cal_t *cal)
{
    return load_blob(NS, "cal", cal, sizeof *cal) || load_blob("radarscan", "cal", cal, sizeof *cal) ||
           load_blob("thermo", "cal", cal, sizeof *cal);
}

void store_save_cal(const touch_cal_t *cal) { save_blob("cal", cal, sizeof *cal); }

int store_load_screen(void)
{
    /* ours, else the WiFi radar's: it may know the screen too. asked by the key: our namespace is
     * there from the first start on (store_save_ran), so asking only when it was not never got there */
    static const char *const FROM[] = { NS, "radarscan" };
    for (int i = 0; i < 2; i++) {
        nvs_handle_t h;
        uint8_t v = 0;
        if (nvs_open(FROM[i], NVS_READONLY, &h) != ESP_OK) continue;
        esp_err_t e = nvs_get_u8(h, "screen", &v);
        nvs_close(h);
        if (e == ESP_OK) return v;
    }
    return -1;
}

void store_save_screen(int profile)
{
    nvs_handle_t h;
    if (nvs_open(NS, NVS_READWRITE, &h) != ESP_OK) return;
    kept(h, nvs_set_u8(h, "screen", (uint8_t)profile), "screen");
}

void store_load_watch(char *text, int cap)
{
    text[0] = 0;
    nvs_handle_t h;
    if (nvs_open(NS, NVS_READONLY, &h) != ESP_OK) return;
    load_str(h, "watch", text, (size_t)cap);
    nvs_close(h);
}

void store_save_watch(const char *text)
{
    nvs_handle_t h;
    if (nvs_open(NS, NVS_READWRITE, &h) != ESP_OK) return;
    kept(h, nvs_set_str(h, "watch", text), "watch");
}

/* the LED's settings as the versions before 4 kept them: six events, no WEATHER. version 2 ended
 * before `red`. read into this, then over the defaults: WEATHER on, as a fresh board has it */
typedef struct { uint8_t version, on[6], level, hold, near, red; } light_v3_t;
_Static_assert(sizeof(light_v3_t) == 11 && offsetof(light_v3_t, red) == 10, "version 3 LED settings are 11 bytes, 2 the first 10");
_Static_assert(LIGHT_WEATHER == 6, "a new LED event goes after the six that versions 2 and 3 kept");

void store_load_light(light_cfg_t *c)
{
    if (load_blob(NS, "light", c, sizeof *c) && c->version == LIGHT_CFG_VERSION) return;
    light_v3_t o;
    memset(&o, 0, sizeof o);
    o.red = LIGHT_RED_4;                               // version 2: the red one on GPIO 4
    const int v3 = load_blob(NS, "light", &o, sizeof o) && o.version == 3;
    const int v2 = !v3 && load_blob(NS, "light", &o, offsetof(light_v3_t, red)) && o.version == 2;
    light_defaults(c);
    if (!v3 && !v2) return;
    memcpy(c->on, o.on, sizeof o.on);
    c->level = o.level;
    c->hold = o.hold;
    c->near = o.near;
    c->red = v3 ? o.red : LIGHT_RED_4;
}

void store_save_light(const light_cfg_t *c) { save_blob("light", c, sizeof *c); }

/* the radar's options: the "scope" blob as 0.16 wrote it, and TYPE, CARDS and SWEEP as a byte each of their own after it.
 * a blob that grew would read as the defaults on a board flashed back to an older version, and lose them all */
_Static_assert(SCOPE_OPT_KEPT == 12, "the \"scope\" blob is 12 bytes in every version before: new options go after it");

void store_load_opt(scope_opt_t *o)
{
    if (!load_blob(NS, "scope", o, SCOPE_OPT_KEPT) || o->version != SCOPE_OPT_VERSION) scope_opt_defaults(o);
    uint8_t type = 0, cards = 0, sweep = 0;
    o->type = load_blob(NS, "labeltype", &type, sizeof type) && type <= 1 ? type : 0;
    o->cards = load_blob(NS, "cards", &cards, sizeof cards) && cards <= 1 ? cards : 0;   // never set: SOLID
    o->sweep = load_blob(NS, "sweep", &sweep, sizeof sweep) && sweep < SWEEPS ? sweep : SWEEP_FULL;
}

void store_save_opt(const scope_opt_t *o)
{
    save_blob("scope", o, SCOPE_OPT_KEPT);
    save_blob("labeltype", &o->type, sizeof o->type);
    save_blob("cards", &o->cards, sizeof o->cards);
    save_blob("sweep", &o->sweep, sizeof o->sweep);
}

int store_load_help(void)
{
    uint8_t v = 0;
    return load_blob(NS, "help", &v, sizeof v) && v <= 2 ? v : 0;
}

void store_save_help(int help)
{
    uint8_t v = (uint8_t)help;
    save_blob("help", &v, sizeof v);
}

int store_load_bare(void)
{
    uint8_t v = 0;
    return load_blob(NS, "bare", &v, sizeof v) && v == 1;
}

void store_save_bare(int bare)
{
    uint8_t v = bare ? 1 : 0;
    save_blob("bare", &v, sizeof v);
}

int store_load_backlight(void)
{
    uint8_t v = 0;
    return load_blob(NS, "backlight", &v, sizeof v) && v < UI_BACKLIGHTS ? v : 0;
}

void store_save_backlight(int step)
{
    uint8_t v = (uint8_t)step;
    save_blob("backlight", &v, sizeof v);
}

int store_load_night(void)
{
    uint8_t v = 0;
    return load_blob(NS, "night", &v, sizeof v) && v < UI_BACKLIGHTS ? v : 0;
}

void store_save_night(int step)
{
    uint8_t v = (uint8_t)step;
    save_blob("night", &v, sizeof v);
}

int store_load_bl_pwm(void)
{
    uint8_t v = 0;
    return load_blob(NS, "blpwm", &v, sizeof v) && v == 1;
}

void store_save_bl_pwm(int on)
{
    uint8_t v = on ? 1 : 0;
    save_blob("blpwm", &v, sizeof v);
}

int store_load_alerts(void)
{
    uint8_t v = WXA_ALL;                               // never set: all of them, as a fresh board has them
    return load_blob(NS, "alerts", &v, sizeof v) && v <= WXA_ALL ? v : WXA_ALL;
}

void store_save_alerts(int mask)
{
    uint8_t v = (uint8_t)mask;
    save_blob("alerts", &v, sizeof v);
}

void store_load_units(wx_units_t *w)
{
    wx_units_t v = { 0, 0, 0, 0 };                     // never set: home's country's own, each of them
    if (!load_blob(NS, "units", &v, sizeof v) || v.temp >= TEMP_UNITS || v.pres >= PRES_UNITS || v.wind >= WIND_UNITS ||
        v.rain >= RAIN_UNITS)
        v = (wx_units_t){ 0, 0, 0, 0 };
    *w = v;
}

void store_save_units(const wx_units_t *w)
{
    save_blob("units", w, sizeof *w);
}

int store_load_names(void)
{
    uint8_t v = NAMES_SOFT;                            // never set: soft, as a fresh board has them
    return load_blob(NS, "names", &v, sizeof v) && v < NAMES_STYLES ? v : NAMES_SOFT;
}

void store_save_names(int style)
{
    uint8_t v = (uint8_t)style;
    save_blob("names", &v, sizeof v);
}

/* SET's WEATHER FOR and LOOK FOR, two bytes of minutes. never set, or one of them not a step of its own: the
 * weather's turns off and the look's ready for them, as a fresh board has them */
void store_load_turns(uint8_t *wx, uint8_t *look)
{
    uint8_t v[2] = { 0, TURN_LOOK_DEFAULT };
    if (!load_blob(NS, "turns", v, sizeof v) || ui_turn_step(v[0], 0, 1) < 0 || ui_turn_step(v[1], 0, 0) < 0) {
        v[0] = 0;
        v[1] = TURN_LOOK_DEFAULT;
    }
    *wx = v[0];
    *look = v[1];
}

void store_save_turns(int wx, int look)
{
    const uint8_t v[2] = { (uint8_t)wx, (uint8_t)look };
    save_blob("turns", v, sizeof v);
}

/* SET's ON SCREEN, one byte, not in the LED's blob (a new version of that one reads as the defaults on a board
 * flashed back): never set, or not 0 or 1, it is on */
int store_load_screen_alarm(void)
{
    uint8_t v = 1;
    if (!load_blob(NS, "ledscreen", &v, sizeof v) || v > 1) v = 1;
    return v;
}

void store_save_screen_alarm(int on)
{
    const uint8_t v = (uint8_t)(on != 0);
    save_blob("ledscreen", &v, sizeof v);
}

/* never set, or not a point on the Earth: round home, as a fresh board has it */
void store_load_sea_at(sea_at_t *a)
{
    sea_at_t v;
    memset(&v, 0, sizeof v);
    if (!load_blob(NS, "seaat", &v, sizeof v) || !(fabsf(v.lat) <= 90.0f) || !(fabsf(v.lon) <= 180.0f) || v.own > 1)
        memset(&v, 0, sizeof v);
    v.place[sizeof v.place - 1] = 0;
    v.country[sizeof v.country - 1] = 0;
    *a = v;
}

void store_save_sea_at(const sea_at_t *a)
{
    save_blob("seaat", a, sizeof *a);
}

int store_load_dome_up(void)
{
    int16_t v = 0;
    if (!load_blob(NS, "domeup", &v, sizeof v) || v < 0 || v > 359) v = 0;
    return v;
}

void store_save_dome_up(int up)
{
    const int16_t v = (int16_t)up;
    save_blob("domeup", &v, sizeof v);
}

int store_load_map_light(void)
{
    uint8_t v = 0;
    if (!load_blob(NS, "maplight", &v, sizeof v) || v > 1) return -1;
    return v;
}

void store_save_map_light(int light)
{
    const uint8_t v = light ? 1 : 0;
    save_blob("maplight", &v, sizeof v);
}

int store_load_map_ships(void)
{
    uint8_t v = 0;
    return load_blob(NS, "mapships", &v, sizeof v) && v == 1;
}

void store_save_map_ships(int ships)
{
    const uint8_t v = ships ? 1 : 0;
    save_blob("mapships", &v, sizeof v);
}

uint32_t store_load_ran(void)
{
    nvs_handle_t h;
    uint32_t v = 0;
    if (nvs_open(NS, NVS_READONLY, &h) != ESP_OK) return 0;
    nvs_get_u32(h, "ran", &v);
    nvs_close(h);
    return v;
}

void store_save_ran(uint32_t s)
{
    nvs_handle_t h;
    if (nvs_open(NS, NVS_READWRITE, &h) != ESP_OK) return;
    kept(h, nvs_set_u32(h, "ran", s), "ran");
}
