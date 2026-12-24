/* words: numbers and times as the panel and the server write them (server's ValueWords and Ticks, the
 * panel's web/js/format.js), English whatever the board: the same words on its screen as in the browser */
#pragma once
#include <stdint.h>

/* a number to so many decimals, the thousands marked: "1,013.25", "-0.8" */
void words_fixed(double value, int decimals, char *out, int size);

/* the decimals that suit a unit as the controller says it: a temperature to a tenth, a humidity whole */
int words_decimals(const char *unit_code, double value);

/* a unit as it is written beside a number: "C" is "°C" */
const char *words_unit(const char *unit_code);

/* a number for its unit: words_fixed with words_decimals */
void words_number(double value, const char *unit_code, char *out, int size);

/* a moment on the display's own clock, in seconds since 1970, in its parts */
typedef struct {
    int year;
    int month;     /* 1 to 12 */
    int mday;      /* 1 to 31 */
    int wday;      /* 0 Sunday to 6 Saturday */
    int hour;
    int minute;
} words_date;

void words_split(int64_t local, words_date *d);

extern const char *const WORDS_DAY[7];       /* "Sunday" */
extern const char *const WORDS_DAY3[7];      /* "Sun" */
extern const char *const WORDS_MONTH[12];    /* "January" */
extern const char *const WORDS_MONTH3[12];   /* "Jan" */

/* about `about` numbers from below lo to above hi, in steps of 1, 2, 2.5 or 5 times a power of ten, at
 * most `most` of them. Returns how many */
int words_ticks(double lo, double hi, int about, double *out, int most);

/* the decimals a step is written with: 2.5 has one, 0.25 two, 5 none (three at most) */
int words_tick_decimals(double step);

/* about `about` times between from and to on the display's clock, on the hour or at midnight, each with
 * its words: "14:00" over a day and a half at most, "Thu 17" over a fortnight, "17 Dec" beyond */
typedef struct {
    int64_t at;
    char words[12];
} words_time;

int words_times(int64_t from, int64_t to, int about, words_time *out, int most);
