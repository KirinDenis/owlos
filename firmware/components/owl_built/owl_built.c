/* owl_built: a screen built into the firmware, and its picture made from the values as they stand
 * (owl_built.h). The words are the server's: ScreenDrawer's for a tile, ValueWords' for a value. */
#include "owl_built.h"

#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "owl_crc.h"
#include "owl_proto.h"
#include "owl_wire.h"
#include "words.h"

#define LAYOUT_VERSION 1
#define SETTINGS_VERSION 1
#define NEWS_VERSION 1              /* of a screen's values and histories */

bool owl_built_layout(owl_built_screen *s, const uint8_t *bytes, size_t n, size_t *used)
{
    memset(s, 0, sizeof *s);
    owl_r r;
    owl_r_init(&r, bytes, n);
    const uint8_t version = owl_r_u8(&r);
    owl_r_str8(&r, s->device, sizeof s->device);
    s->columns = owl_r_u8(&r);
    s->rows = owl_r_u8(&r);
    const int count = owl_r_u8(&r);
    if (r.bad || version != LAYOUT_VERSION || s->device[0] == 0 || s->columns == 0 || s->rows == 0 || count < 1 ||
        count > OWL_SCREEN_TILES) {
        return false;
    }
    for (int i = 0; i < count; i++) {
        owl_built_tile *t = &s->tiles[i];
        const uint8_t kind = owl_r_u8(&r);
        t->x = owl_r_u8(&r);
        t->y = owl_r_u8(&r);
        t->w = owl_r_u8(&r);
        t->h = owl_r_u8(&r);
        if (kind > OWL_TILE_CLOCK || t->w == 0 || t->h == 0) {
            return false;
        }
        t->kind = (owl_tile_kind)kind;
    }
    if (r.bad) {
        return false;
    }
    s->tile_n = count;
    s->key = owl_crc32(0, bytes, r.at);
    *used = r.at;
    return true;
}

/* the settings' tiles read: into s when keep, else only checked */
static bool read_tiles(owl_r *r, owl_built_screen *s, bool keep)
{
    for (int i = 0; i < s->tile_n; i++) {
        owl_built_tile t;
        owl_r_str8(r, t.title, sizeof t.title);
        t.source = owl_r_u8(r);
        owl_r_str8(r, t.device, sizeof t.device);
        owl_r_str8(r, t.name, sizeof t.name);
        t.min = owl_r_f32(r);
        t.max = owl_r_f32(r);
        t.hours = owl_r_u16(r);
        if (r->bad || t.source > OWL_SOURCE_OTHER || (t.source == OWL_SOURCE_OWN && (t.device[0] == 0 || t.name[0] == 0))) {
            return false;
        }
        if (keep) {
            owl_built_tile *to = &s->tiles[i];
            memcpy(to->title, t.title, sizeof to->title);
            to->source = t.source;
            memcpy(to->device, t.device, sizeof to->device);
            memcpy(to->name, t.name, sizeof to->name);
            to->min = t.min;
            to->max = t.max;
            to->hours = t.hours;
        }
    }
    return true;
}

uint8_t owl_built_settings(owl_built_screen *s, const uint8_t *bytes, size_t n)
{
    for (int pass = 0; pass < 2; pass++) {
        /* the first pass checks it all, the second keeps it: half a set of settings is never kept */
        owl_r r;
        owl_r_init(&r, bytes, n);
        const uint8_t version = owl_r_u8(&r);
        const uint32_t key = owl_r_u32(&r);
        const int32_t offset = owl_r_i32(&r);
        const uint64_t change = owl_r_u64(&r);
        const int32_t after = owl_r_i32(&r);
        char name[OWL_BUILT_TITLE + 1];
        owl_r_str8(&r, name, sizeof name);
        const int count = owl_r_u8(&r);
        if (r.bad || version != SETTINGS_VERSION || key != s->key || count != s->tile_n) {
            return OWL_DONE_UNUSABLE;
        }
        if (!read_tiles(&r, s, pass == 1) || !owl_r_done(&r)) {
            return OWL_DONE_UNUSABLE;
        }
        if (pass == 1) {
            s->offset = offset;
            s->change_ms = change;
            s->after = after;
            memcpy(s->name, name, sizeof s->name);
            s->settings_crc = owl_crc32(0, bytes, n);
        }
    }
    return OWL_DONE_KEPT;
}

bool owl_built_from(owl_built_screen *s, const uint8_t *blob, size_t n)
{
    size_t used = 0;
    return owl_built_layout(s, blob, n, &used) && owl_built_settings(s, blob + used, n - used) == OWL_DONE_KEPT;
}

int32_t owl_built_offset(const owl_built_screen *s, int64_t utc_ms)
{
    const bool changed = s->change_ms != 0 && utc_ms >= (int64_t)s->change_ms;
    return changed ? s->after : s->offset;
}

int64_t owl_built_local(const owl_built_screen *s, int64_t utc_ms)
{
    return utc_ms / 1000 + owl_built_offset(s, utc_ms);
}

/* -- the words of a tile, as the server writes them ----------------------------------------------------- */

/* a bool's words, true first (ValueWords.BoolWords) */
static const char *bool_words(const char *name, bool on)
{
    if (strcmp(name, "motion") == 0) {
        return on ? "Motion" : "No motion";
    }
    if (strcmp(name, "pressed") == 0) {
        return on ? "Pressed" : "Released";
    }
    if (strcmp(name, "online") == 0) {
        return on ? "Online" : "Offline";
    }
    if (strcmp(name, "on") == 0) {
        return on ? "On" : "Off";
    }
    return on ? "Yes" : "No";
}

/* a graph's span in words (ScreenDrawer.SpanWords): "6 h", "1 day", "1 week" */
static void span_words(int hours, char *out, int size)
{
    if (hours < 24) {
        snprintf(out, (size_t)size, "%d h", hours);
    } else if (hours == 24) {
        snprintf(out, (size_t)size, "1 day");
    } else if (hours == 168) {
        snprintf(out, (size_t)size, "1 week");
    } else if (hours == 720) {
        snprintf(out, (size_t)size, "1 month");
    } else if (hours % 24 == 0) {
        snprintf(out, (size_t)size, "%d days", hours / 24);
    } else {
        snprintf(out, (size_t)size, "%d h", hours);
    }
}

/* how long ago (ValueWords.Ago): "now", "20 s ago", "5 min ago", "3 h ago", "yesterday", "4 days ago" */
static void ago_words(int32_t s, char *out, int size)
{
    if (s < 10) {
        snprintf(out, (size_t)size, "now");
    } else if (s < 60) {
        snprintf(out, (size_t)size, "%d s ago", (int)(s / 10 * 10));
    } else if (s < 3600) {
        snprintf(out, (size_t)size, "%d min ago", (int)(s / 60));
    } else if (s < 86400) {
        snprintf(out, (size_t)size, "%d h ago", (int)(s / 3600));
    } else if (s / 86400 == 1) {
        snprintf(out, (size_t)size, "yesterday");
    } else {
        snprintf(out, (size_t)size, "%d days ago", (int)(s / 86400));
    }
}

/* a device state that is a problem, in a few words for the screen; NULL when it is none */
static const char *problem_words(const char *state)
{
    if (state == NULL || strcmp(state, "ok") == 0 || strcmp(state, "warming_up") == 0 || strcmp(state, "starting") == 0) {
        return NULL;
    }
    if (strcmp(state, "no_answer") == 0) {
        return "It does not answer.";
    }
    if (strcmp(state, "bad_pins") == 0) {
        return "Its pins do not suit it.";
    }
    if (strcmp(state, "unknown_driver") == 0) {
        return "This firmware has no such driver.";
    }
    return state;
}

/* a value on a tile, by its type, as ValueWords writes it: a number with its unit, a bool's words by its name, a
 * text as it is; a switch's state, a gauge's number */
static void value_words(const owl_built_tile *b, uint8_t type, double number, const char *text, const char *unit, const char *name,
                        owl_built_words *words, int i, owl_tile *t)
{
    switch (type) {
    case OWL_BOOL:
        t->value = bool_words(name, number != 0.0);
        if (b->kind == OWL_TILE_SWITCH) {
            t->on = number != 0.0 ? 1 : 0;
        }
        break;
    case OWL_TEXT:
        snprintf(words->value[i], sizeof words->value[i], "%s", text != NULL ? text : "");
        t->value = words->value[i];
        break;
    default:
        words_number(number, unit, words->value[i], (int)sizeof words->value[i]);
        t->value = words->value[i];
        t->unit = words_unit(unit);
        t->unit_code = unit;
        if (b->kind == OWL_TILE_GAUGE) {
            t->has_number = true;
            t->number = (float)number;
        }
        break;
    }
}

/* the day under a value in words (ScreenDrawer.DayFoot): "Day 20.1 to 22.5 °C", its lowest and highest with the
 * value as it is now (now: NULL when it has no number); a bool's "Motion 6 % of the day" */
static void day_words(const owl_point *p, int n, bool is_bool, const char *name, const double *now, const char *unit, char *out,
                      int size)
{
    if (is_bool) {
        double share = 0.0;
        for (int i = 0; i < n; i++) {
            share += (double)p[i].avg;
        }
        snprintf(out, (size_t)size, "%s %ld %% of the day", bool_words(name, true), lround(share / (double)n * 100.0));
        return;
    }
    double lo = (double)p[0].min;
    double hi = (double)p[0].max;
    for (int i = 1; i < n; i++) {
        lo = fmin(lo, (double)p[i].min);
        hi = fmax(hi, (double)p[i].max);
    }
    if (now != NULL && isfinite(*now)) {
        lo = fmin(lo, *now);
        hi = fmax(hi, *now);
    }
    char a[24];
    char z[24];
    words_number(lo, unit, a, (int)sizeof a);
    words_number(hi, unit, z, (int)sizeof z);
    const char *written = words_unit(unit);
    if (written[0] != '\0') {
        snprintf(out, (size_t)size, "Day %s to %s %s", a, z, written);
    } else {
        snprintf(out, (size_t)size, "Day %s to %s", a, z);
    }
}

/* the tile's history from the server, if it sent one: its steps, ending where they end; under a value or a switch
 * the day in words, where its foot says nothing else. A graph with none yet waits for it */
static void history_into(const owl_built_tile *b, const owl_built_news *news, int i, int64_t utc_ms, const char *name,
                         const double *now, owl_built_words *words, owl_tile *t)
{
    const owl_built_history *h = news != NULL && news->has_histories && news->histories[i].known ? &news->histories[i] : NULL;
    if (h == NULL) {
        if (b->kind == OWL_TILE_GRAPH && t->foot[0] == '\0' && (t->look == OWL_LOOK_LIVE || t->look == OWL_LOOK_STALE)) {
            /* a history is the store's (docs/ARCHITECTURE.md 11.1): the server sends it */
            t->look = OWL_LOOK_PENDING;
            t->foot = "Its history comes from the server.";
        }
        return;
    }
    t->series = news->points + h->first;
    t->series_n = h->n;
    t->span_s = h->span_s;
    t->is_bool = h->is_bool;
    if (utc_ms != OWL_NO_TIME && utc_ms > h->end_ms) {
        const int64_t late = (utc_ms - h->end_ms) / 1000;
        t->late_s = late < h->span_s ? (int32_t)late : h->span_s;
    }
    if ((b->kind == OWL_TILE_VALUE || b->kind == OWL_TILE_SWITCH) && t->foot[0] == '\0' && h->n > 0) {
        day_words(t->series, h->n, h->is_bool, name, now, t->unit_code, words->foot[i], (int)sizeof words->foot[i]);
        t->foot = words->foot[i];
    }
}

static void own_tile(const owl_built_tile *b, const owl_built_value *v, const owl_built_news *news, int i, int64_t utc_ms,
                     owl_built_words *words, owl_tile *t)
{
    if (!v->known) {
        t->look = OWL_LOOK_MISSING;
        t->foot = "Its controller has no such value now.";
        return;
    }
    const char *problem = problem_words(v->state);
    if (v->age_s < 0) {
        /* nothing read yet: no number to show - a sensor on its way, or one that is wrong */
        t->look = problem != NULL ? OWL_LOOK_MISSING : OWL_LOOK_PENDING;
        t->foot = problem != NULL ? problem : "Starting.";
        return;
    }
    if (problem != NULL) {
        /* the last reading, dimmed, with its age: a number that stopped coming looks stopped */
        t->look = OWL_LOOK_STALE;
        ago_words(v->age_s, words->note[i], (int)sizeof words->note[i]);
        t->note = words->note[i];
        t->foot = problem;
    } else if (v->state != NULL && strcmp(v->state, "warming_up") == 0) {
        t->look = OWL_LOOK_PENDING;         /* its numbers still settle: a CCS811's first 20 minutes */
        t->foot = "Warming up.";
    }
    value_words(b, v->type, v->number, v->text, v->unit != NULL ? v->unit : "", b->name, words, i, t);
    const bool numeric = v->type == OWL_INT || v->type == OWL_FLOAT;
    history_into(b, news, i, utc_ms, b->name, numeric ? &v->number : NULL, words, t);
}

/* how long ago, from a moment in Unix ms to now */
static void ago_since(int64_t utc_ms, int64_t since_ms, char *out, int size)
{
    const int64_t s = (utc_ms - since_ms) / 1000;
    ago_words(s < 0 ? 0 : s > INT32_MAX ? INT32_MAX : (int32_t)s, out, size);
}

/* another controller's value, as the server sent it and as the server's picture shows it: offline dimmed with its
 * age, a wish that waits, a value no longer there with why. Out of its session, this controller dims them too */
static void other_tile(const owl_built_tile *b, const owl_built_news *news, int i, int64_t utc_ms, bool online, owl_built_words *words,
                       owl_tile *t)
{
    const owl_built_other *o = news != NULL && news->has_values && news->others[i].known ? &news->others[i] : NULL;
    if (o == NULL) {
        t->look = OWL_LOOK_PENDING;
        t->foot = "Waiting for the server.";
        return;
    }
    if (o->state == OWL_OTHER_NO_CONTROLLER || o->state == OWL_OTHER_NO_VALUE) {
        t->look = OWL_LOOK_MISSING;
        t->foot = o->state == OWL_OTHER_NO_CONTROLLER ? "Its controller is no longer here." : "Its controller has no such value now.";
        return;
    }
    value_words(b, o->type, o->number, o->text, o->unit, o->name, words, i, t);
    if (o->state == OWL_OTHER_OFFLINE || !online) {
        const int64_t since = o->state == OWL_OTHER_OFFLINE ? o->at_ms : news->values_ms;
        t->look = OWL_LOOK_STALE;
        if (utc_ms != OWL_NO_TIME && since > 0) {
            ago_since(utc_ms, since, words->note[i], (int)sizeof words->note[i]);
            t->note = words->note[i];
        }
    } else if (o->state == OWL_OTHER_WAITING) {
        t->look = OWL_LOOK_WAITING;
        t->foot = "Waiting for the controller.";
    }
    const bool numeric = o->type == OWL_INT || o->type == OWL_FLOAT;
    history_into(b, news, i, utc_ms, o->name, numeric ? &o->number : NULL, words, t);
}

void owl_built_picture(const owl_built_screen *s, const owl_built_value *values, const owl_built_news *news, int64_t utc_ms,
                       bool online, owl_built_words *words, owl_tile *tiles, owl_picture *p)
{
    p->columns = s->columns;
    p->rows = s->rows;
    p->tiles = tiles;
    p->tile_n = s->tile_n;
    p->name = s->name;
    p->link = online ? OWL_LINK_ONLINE : OWL_LINK_OFFLINE;
    p->theme = OWL_THEME_ARCTIC;
    p->has_offset = utc_ms != OWL_NO_TIME;
    p->offset_s = p->has_offset ? owl_built_offset(s, utc_ms) : 0;
    p->local_now = p->has_offset ? owl_built_local(s, utc_ms) : OWL_NO_TIME;
    for (int i = 0; i < s->tile_n; i++) {
        const owl_built_tile *b = &s->tiles[i];
        owl_tile *t = &tiles[i];
        memset(t, 0, sizeof *t);
        t->kind = b->kind;
        t->x = b->x;
        t->y = b->y;
        t->w = b->w;
        t->h = b->h;
        t->label = b->title;
        t->value = "";
        t->unit = "";
        t->unit_code = "";
        t->foot = "";
        t->note = "";
        t->span = "";
        t->look = OWL_LOOK_LIVE;
        t->on = -1;
        t->min = b->min;
        t->max = b->max;
        words->value[i][0] = 0;
        words->note[i][0] = 0;
        words->span[i][0] = 0;
        words->foot[i][0] = 0;
        if (b->kind == OWL_TILE_GRAPH) {
            span_words(b->hours > 0 ? b->hours : 24, words->span[i], (int)sizeof words->span[i]);
            t->span = words->span[i];
        }
        switch (b->source) {
        case OWL_SOURCE_OWN:
            own_tile(b, &values[i], news, i, utc_ms, words, t);
            break;
        case OWL_SOURCE_OTHER:
            other_tile(b, news, i, utc_ms, online, words, t);
            break;
        default:
            break;      /* a clock: the server gone is said at the top of the screen, its time goes on */
        }
    }
}

void owl_built_values(const owl_built_screen *s, const owl_node *n, const int32_t *ages_s, owl_built_value *out)
{
    for (int i = 0; i < s->tile_n; i++) {
        const owl_built_tile *b = &s->tiles[i];
        owl_built_value *v = &out[i];
        memset(v, 0, sizeof *v);
        v->age_s = -1;
        if (b->source != OWL_SOURCE_OWN) {
            continue;
        }
        int d = -1;
        for (int k = 0; k < n->wiring.count; k++) {
            if (strcmp(n->wiring.devices[k].id, b->device) == 0) {
                d = k;
                break;
            }
        }
        const int at = d >= 0 ? owl_values_find(&n->values, b->device, b->name) : -1;
        if (at < 0) {
            continue;
        }
        const owl_value *x = &n->values.items[at];
        v->known = true;
        v->type = x->type;
        v->unit = x->unit != NULL ? x->unit : "";
        v->number = x->type == OWL_FLOAT ? (double)x->v.f : x->type == OWL_INT ? (double)x->v.i : x->type == OWL_BOOL ? (x->v.b ? 1.0 : 0.0) : 0.0;
        v->text = x->text;
        v->age_s = ages_s[d];
        v->state = n->state[d] >= 0 ? n->values.items[n->state[d]].text : NULL;
    }
}

static uint32_t crc_words(uint32_t crc, const char *s)
{
    return owl_crc32(crc, s, strlen(s) + 1);            /* with its end: "a" + "b" is not "ab" + "" */
}

uint32_t owl_built_signature(const owl_picture *p)
{
    const int64_t minute = p->local_now == OWL_NO_TIME ? -1 : p->local_now / 60;
    uint32_t crc = owl_crc32(0, &minute, sizeof minute);
    const int32_t whole[4] = { (int32_t)p->link, (int32_t)p->theme, p->has_offset ? 1 : 0, p->offset_s };
    crc = owl_crc32(crc, whole, sizeof whole);
    crc = crc_words(crc, p->name != NULL ? p->name : "");
    for (int i = 0; i < p->tile_n; i++) {
        const owl_tile *t = &p->tiles[i];
        const uint8_t small[3] = { (uint8_t)t->look, (uint8_t)t->on, (uint8_t)t->has_number };
        crc = owl_crc32(crc, small, sizeof small);
        crc = crc_words(crc, t->label);
        crc = crc_words(crc, t->value);
        crc = crc_words(crc, t->unit);
        crc = crc_words(crc, t->foot);
        crc = crc_words(crc, t->note);
        crc = crc_words(crc, t->span);
    }
    return crc;
}

void owl_built_draw(const owl_picture *p, uint32_t *work, uint16_t *out, int pixels, owl_built_put put, void *ctx)
{
    owl_plan plan;
    owl_screen_plan(p, &plan);
    int rows = pixels / p->w;
    rows = rows < 1 ? 1 : rows;
    for (int y = 0; y < p->h; y += rows) {
        canvas_t cv = { work, y, y + rows <= p->h ? rows : p->h - y, p->w };
        owl_screen_strip(&cv, p, &plan);
        gfx_pack565(&cv, out, 0);
        put(ctx, out, (size_t)cv.w * (size_t)cv.h);
    }
}

int owl_built_wire(owl_built_run *runs, int count, const owl_node *n)
{
    int found = 0;
    for (int i = 0; i < count; i++) {
        owl_built_run *r = &runs[i];
        r->place = -1;
        r->itself = false;
        for (int d = 0; d < n->wiring.count; d++) {
            if (n->driver[d] != NULL && n->driver[d]->kind == OWL_CAT_DISPLAY && strcmp(n->wiring.devices[d].id, r->screen.device) == 0) {
                r->place = d;
                r->itself = true;
                r->again = true;
                found++;
                break;
            }
        }
    }
    return found;
}

owl_built_run *owl_built_of(owl_built_run *runs, int count, int place)
{
    for (int i = 0; i < count; i++) {
        if (runs[i].place >= 0 && runs[i].place == place) {
            return &runs[i];
        }
    }
    return NULL;
}

bool owl_built_due(owl_built_run *run, const owl_node *n, const int32_t *ages_s, int64_t utc_ms, bool online,
                   owl_built_frame *frame)
{
    if (!run->itself || run->place < 0) {
        return false;
    }
    owl_built_values(&run->screen, n, ages_s, frame->values);
    owl_built_picture(&run->screen, frame->values, run->news, utc_ms, online, &frame->words, frame->tiles, &frame->picture);
    frame->signature = owl_built_signature(&frame->picture);
    return run->again || frame->signature != run->signature;
}

/* -- what only the server knows for a screen: its other values, its histories (docs/PROTOCOL.md 8.2, 8.3) -- */

static owl_built_news *news_of(owl_built_run *run)
{
    if (run->news == NULL) {
        run->news = (owl_built_news *)calloc(1, sizeof *run->news);
    }
    return run->news;
}

void owl_built_forget(owl_built_run *run)
{
    if (run->news != NULL) {
        free(run->news->points);
        free(run->news);
        run->news = NULL;
    }
}

/* text into out, cut at a letter when it is longer than out holds: never half of one */
static void cut_copy(char *out, size_t size, const char *text)
{
    size_t n = strlen(text);
    if (n > size - 1) {
        n = size - 1;
        while (n > 0 && ((unsigned char)text[n] & 0xc0) == 0x80) {
            n--;                            /* text[n] goes on with a letter begun before it: that letter goes */
        }
    }
    memcpy(out, text, n);
    out[n] = 0;
}

uint8_t owl_built_take_values(owl_built_run *run, const uint8_t *bytes, size_t n, int64_t utc_ms)
{
    const owl_built_screen *s = &run->screen;
    for (int pass = 0; pass < 2; pass++) {
        /* the first pass checks them all, the second keeps them: half of them is never kept */
        owl_built_news *news = NULL;
        if (pass == 1) {
            news = news_of(run);
            if (news == NULL) {
                return OWL_DONE_UNUSABLE;   /* no room for them now: the next ones may find it */
            }
            memset(news->others, 0, sizeof news->others);
        }
        owl_r r;
        owl_r_init(&r, bytes, n);
        const uint8_t version = owl_r_u8(&r);
        const uint32_t settings = owl_r_u32(&r);
        const int count = owl_r_u8(&r);
        if (r.bad || version != NEWS_VERSION || settings != s->settings_crc || count > s->tile_n) {
            return OWL_DONE_UNUSABLE;
        }
        for (int i = 0; i < count; i++) {
            const int tile = owl_r_u8(&r);
            const uint8_t state = owl_r_u8(&r);
            const uint8_t type = owl_r_u8(&r);
            char name[OWL_BUILT_ID + 1];
            char unit[OWL_BUILT_ID + 1];
            char text[256];
            owl_r_str8(&r, name, sizeof name);
            owl_r_str8(&r, unit, sizeof unit);
            double number = 0.0;
            text[0] = 0;
            if (type == OWL_INT) {
                number = (double)owl_r_i32(&r);
            } else if (type == OWL_FLOAT) {
                number = (double)owl_r_f32(&r);
            } else if (type == OWL_BOOL) {
                number = owl_r_u8(&r) != 0 ? 1.0 : 0.0;
            } else {
                owl_r_str8(&r, text, sizeof text);
            }
            const uint64_t at = owl_r_u64(&r);
            if (r.bad || tile >= s->tile_n || state > OWL_OTHER_NO_VALUE || type > OWL_BOOL || at > (uint64_t)INT64_MAX) {
                return OWL_DONE_UNUSABLE;
            }
            if (news != NULL) {
                owl_built_other *o = &news->others[tile];
                o->known = true;
                o->state = state;
                o->type = type;
                memcpy(o->name, name, sizeof o->name);
                memcpy(o->unit, unit, sizeof o->unit);
                cut_copy(o->text, sizeof o->text, text);
                o->number = number;
                o->at_ms = (int64_t)at;
            }
        }
        if (!owl_r_done(&r)) {
            return OWL_DONE_UNUSABLE;
        }
        if (news != NULL) {
            news->has_values = true;
            news->values_ms = utc_ms;
        }
    }
    run->again = true;
    return OWL_DONE_KEPT;
}

uint8_t owl_built_take_histories(owl_built_run *run, const uint8_t *bytes, size_t n)
{
    const owl_built_screen *s = &run->screen;
    owl_built_history kept[OWL_SCREEN_TILES];
    owl_point *points = NULL;
    int total = 0;
    for (int pass = 0; pass < 2; pass++) {
        /* the first pass checks them and counts their steps, the second keeps them */
        memset(kept, 0, sizeof kept);
        owl_r r;
        owl_r_init(&r, bytes, n);
        const uint8_t version = owl_r_u8(&r);
        const uint32_t settings = owl_r_u32(&r);
        const int count = owl_r_u8(&r);
        bool good = !r.bad && version == NEWS_VERSION && settings == s->settings_crc && count <= s->tile_n;
        int at = 0;
        for (int i = 0; good && i < count; i++) {
            const int tile = owl_r_u8(&r);
            const uint8_t flags = owl_r_u8(&r);
            const uint32_t span = owl_r_u32(&r);
            const int steps = owl_r_u8(&r);
            const uint64_t end = owl_r_u64(&r);
            const int count_steps = owl_r_u8(&r);
            good = !r.bad && tile < s->tile_n && !kept[tile].known && span > 0 && span <= (uint32_t)INT32_MAX && steps > 0 &&
                   steps <= OWL_SERIES_MAX && end <= (uint64_t)INT64_MAX;
            if (good) {
                owl_built_history *h = &kept[tile];
                h->known = true;
                h->is_bool = (flags & 1) != 0;
                h->span_s = (int32_t)span;
                h->end_ms = (int64_t)end;
                h->first = (uint16_t)at;
                h->n = (uint16_t)count_steps;
            }
            int last = -1;
            for (int k = 0; good && k < count_steps; k++) {
                const int step = owl_r_u8(&r);
                const float avg = owl_r_f32(&r);
                const float lo = owl_r_f32(&r);
                const float hi = owl_r_f32(&r);
                good = !r.bad && step < steps && step > last;      /* oldest first, each step once */
                last = step;
                if (good && points != NULL) {
                    owl_point *p = &points[at];
                    p->at = (int32_t)(((double)step + 0.5) * (double)span / (double)steps);
                    p->avg = avg;
                    p->min = lo;
                    p->max = hi;
                }
                at++;
            }
        }
        if (!good || !owl_r_done(&r)) {
            free(points);
            return OWL_DONE_UNUSABLE;
        }
        if (pass == 0) {
            total = at;
            points = (owl_point *)malloc((size_t)(total > 0 ? total : 1) * sizeof *points);
            if (points == NULL) {
                return OWL_DONE_UNUSABLE;   /* no room for them now: the next ones may find it */
            }
        }
    }
    owl_built_news *news = news_of(run);
    if (news == NULL) {
        free(points);
        return OWL_DONE_UNUSABLE;
    }
    free(news->points);
    news->points = points;
    news->point_n = total;
    memcpy(news->histories, kept, sizeof kept);
    news->has_histories = true;
    run->again = true;
    return OWL_DONE_KEPT;
}
