#include "words.h"

#include <math.h>
#include <stdio.h>
#include <string.h>

const char *const WORDS_DAY[7] = { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };
const char *const WORDS_DAY3[7] = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
const char *const WORDS_MONTH[12] = { "January", "February", "March", "April", "May", "June", "July", "August",
                                      "September", "October", "November", "December" };
const char *const WORDS_MONTH3[12] = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

void words_fixed(double value, int decimals, char *out, int size)
{
    if (size <= 0) {
        return;
    }
    if (decimals < 0) {
        decimals = 0;
    }
    char plain[48];
    snprintf(plain, sizeof plain, "%.*f", decimals, value);
    /* the figures before the point, in threes from it */
    const char *figures = plain[0] == '-' ? plain + 1 : plain;
    const char *point = strchr(figures, '.');
    int whole = point != NULL ? (int)(point - figures) : (int)strlen(figures);
    char marked[64];
    int n = 0;
    if (plain[0] == '-') {
        marked[n++] = '-';
    }
    for (int i = 0; i < whole && n < (int)sizeof marked - 2; i++) {
        if (i > 0 && (whole - i) % 3 == 0) {
            marked[n++] = ',';
        }
        marked[n++] = figures[i];
    }
    marked[n] = '\0';
    snprintf(out, (size_t)size, "%s%s", marked, point != NULL ? point : "");
}

int words_decimals(const char *unit_code, double value)
{
    if (strcmp(unit_code, "C") == 0) {
        return 1;
    }
    static const char *const WHOLE[] = { "%", "hPa", "lx", "dBm", "deg", "ms", "ppm", "ppb" };
    for (int i = 0; i < (int)(sizeof WHOLE / sizeof WHOLE[0]); i++) {
        if (strcmp(unit_code, WHOLE[i]) == 0) {
            return 0;
        }
    }
    if (strcmp(unit_code, "V") == 0) {
        return 2;
    }
    return value == floor(value) ? 0 : 2;
}

const char *words_unit(const char *unit_code)
{
    if (strcmp(unit_code, "C") == 0) {
        return "\xC2\xB0" "C";
    }
    if (strcmp(unit_code, "deg") == 0) {
        return "\xC2\xB0";
    }
    return unit_code;
}

void words_number(double value, const char *unit_code, char *out, int size)
{
    words_fixed(value, words_decimals(unit_code, value), out, size);
}

void words_split(int64_t local, words_date *d)
{
    /* days since 1970 to the calendar: Howard Hinnant's days_from_civil, turned round */
    int64_t days = local >= 0 ? local / 86400 : -((-local + 86399) / 86400);
    int64_t second = local - days * 86400;
    d->hour = (int)(second / 3600);
    d->minute = (int)(second % 3600 / 60);
    d->wday = (int)(((days % 7) + 7 + 4) % 7);   /* 1 January 1970 was a Thursday */
    int64_t z = days + 719468;
    const int64_t era = (z >= 0 ? z : z - 146096) / 146097;
    const int64_t doe = z - era * 146097;
    const int64_t yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
    const int64_t doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    const int64_t mp = (5 * doy + 2) / 153;
    d->mday = (int)(doy - (153 * mp + 2) / 5 + 1);
    d->month = (int)(mp < 10 ? mp + 3 : mp - 9);
    d->year = (int)(yoe + era * 400 + (d->month <= 2 ? 1 : 0));
}

int words_ticks(double lo, double hi, int about, double *out, int most)
{
    double raw = (hi - lo) / (about > 1 ? about : 1);
    if (!(raw > 0.0) || !isfinite(raw)) {
        raw = 1.0;
    }
    const double power = pow(10.0, floor(log10(raw)));
    double step = 10.0 * power;
    static const double STEPS[] = { 1.0, 2.0, 2.5, 5.0, 10.0 };
    for (int i = 0; i < 5; i++) {
        if (STEPS[i] * power >= raw) {
            step = STEPS[i] * power;
            break;
        }
    }
    const double first = floor(lo / step) * step;
    const double last = ceil(hi / step) * step;
    int n = 0;
    for (double v = first; v <= last + step / 2.0 && n < most && n < 50; v += step) {
        out[n++] = rint(v / step) * step;
    }
    return n;
}

int words_tick_decimals(double step)
{
    char text[48];
    snprintf(text, sizeof text, "%.6f", rint(step * 1e6) / 1e6);
    char *point = strchr(text, '.');
    if (point == NULL) {
        return 0;
    }
    int n = (int)strlen(point + 1);
    while (n > 0 && point[n] == '0') {
        n--;
    }
    return n < 3 ? n : 3;
}

static void time_words(int64_t at, int64_t span, char *out, int size)
{
    words_date d;
    words_split(at, &d);
    if (span <= 36 * 3600) {
        snprintf(out, (size_t)size, "%02d:%02d", d.hour, d.minute);
    } else if (span <= 14 * 86400) {
        snprintf(out, (size_t)size, "%s %d", WORDS_DAY3[d.wday], d.mday);
    } else {
        snprintf(out, (size_t)size, "%d %s", d.mday, WORDS_MONTH3[d.month - 1]);
    }
}

int words_times(int64_t from, int64_t to, int about, words_time *out, int most)
{
    static const int64_t STEPS[] = {
        60, 300, 600, 900, 1800, 3600, 7200, 10800, 21600, 43200, 86400, 172800, 604800, 1209600,
    };
    const int64_t span = to - from;
    int64_t step = 30 * 86400;
    for (int i = 0; i < (int)(sizeof STEPS / sizeof STEPS[0]); i++) {
        if ((double)span / (double)STEPS[i] <= (double)(about + 1)) {
            step = STEPS[i];
            break;
        }
    }
    const int64_t midnight = (from >= 0 ? from / 86400 : -((-from + 86399) / 86400)) * 86400;
    int64_t t;
    if (step >= 86400) {
        t = midnight + 86400;
    } else {
        int64_t steps = (from - midnight + step - 1) / step;   /* the next whole step of the day */
        t = midnight + step * steps;
    }
    int n = 0;
    while (t < to && n < most && n < 50) {
        out[n].at = t;
        time_words(t, span, out[n].words, (int)sizeof out[n].words);
        n++;
        t += step;
    }
    return n;
}
