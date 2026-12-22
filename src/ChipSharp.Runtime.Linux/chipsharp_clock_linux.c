// ChipSharp runtime for Linux x86-64 programs: the clock (DateTime.Now, UtcNow, Today, ChipSharp.Hardware's Clock.Start)
// and the uptime (Stopwatch, Environment.TickCount): the twin of the windows-x64 runtime's chipsharp_clock.c.
//
// Freestanding: no headers and no C library; the system calls are chipsharp_runtime_linux.c's.
//
//   ChipSharp_Runtime_ClockUtcTicks      DateTime.UtcNow: Linux's clock (clock_gettime CLOCK_REALTIME, as .NET reads it
//                                        there), in ticks of 100 ns since 1 January 0001
//   ChipSharp_Runtime_ClockLocalTicks    DateTime.Now: that, moved by the time zone's offset now
//   ChipSharp_Runtime_LocalUtcOffset     the time zone's offset now, from where .NET takes the local zone on Linux: the
//                                        environment variable TZ (":<file>", an absolute file, or a name under
//                                        /usr/share/zoneinfo; set but empty: UTC), else /etc/localtime. The file is a
//                                        TZif (RFC 8536): the offset of the last transition at or before now, or, after
//                                        its last one, its footer's POSIX TZ rule ("CET-1CEST,M3.5.0,M10.5.0/3"). No file
//                                        or one that cannot be read: UTC
//   ChipSharp_Runtime_ClockStart         Clock.Start: from then on a software clock, as on a chip and on Windows (Now is
//                                        UtcNow, the offset 0)
//   ChipSharp_Runtime_ClockTimestamp,    Stopwatch.GetTimestamp and Frequency: CLOCK_MONOTONIC in nanoseconds, and
//   ChipSharp_Runtime_ClockFrequency     1,000,000,000, as .NET's on Linux
//   ChipSharp_Runtime_ClockElapsedTicks  Stopwatch.GetElapsedTime's ticks, as .NET computes them
//   ChipSharp_Runtime_ClockTickCount64   Environment.TickCount64: milliseconds of CLOCK_MONOTONIC (since Linux started)
//   ChipSharp_Runtime_DelayMilliseconds, ChipSharp.Hardware's Timing.DelayMilliseconds and DelayMicroseconds: at least
//   ChipSharp_Runtime_DelayMicroseconds  the time given, by CLOCK_MONOTONIC (nanosleep for most of a long one), as the
//                                        windows-x64 runtime's by its performance counter

#define SYS_READ 0
#define SYS_CLOSE 3
#define SYS_NANOSLEEP 35
#define SYS_CLOCK_GETTIME 228
#define SYS_OPENAT 257
#define AT_FDCWD (-100)
#define O_CLOEXEC 02000000
#define CLOCK_REALTIME 0
#define CLOCK_MONOTONIC 1

// The ticks from 1 January 0001 to 1 January 1970, where Linux's clock counts from.
#define UNIX_EPOCH_TICKS 621355968000000000LL
#define TICKS_PER_SECOND 10000000LL
#define NANOSECONDS_PER_SECOND 1000000000LL

// The biggest time zone file read (the fat ones of tzdata are a few KB).
#define ZONE_BYTES 65536
#define ZONE_PATH_BYTES 4096

long chipsharp_linux_syscall(long number, long a, long b, long c, long d, long e, long f);
extern char **chipsharp_linux_environment;

typedef struct
{
    long long seconds;
    long long nanoseconds;
} time_value;

// The software clock, once Clock.Start has set it: the date's ticks, and the timestamp then.
static int clock_started;
static long long clock_ticks;
static long long clock_count;

static time_value clock_now(long which)
{
    time_value now = {0, 0};
    chipsharp_linux_syscall(SYS_CLOCK_GETTIME, which, (long)&now, 0, 0, 0, 0);
    return now;
}

long long ChipSharp_Runtime_ClockTimestamp(void)
{
    time_value now = clock_now(CLOCK_MONOTONIC);
    return now.seconds * NANOSECONDS_PER_SECOND + now.nanoseconds;
}

long long ChipSharp_Runtime_ClockFrequency(void)
{
    return NANOSECONDS_PER_SECOND;
}

// .NET's (long)((end - start) * (10,000,000.0 / Frequency)): whole numbers when the frequency divides 10,000,000; else
// the double, towards zero, saturated as .NET's is (the windows-x64 runtime's, the same).
long long ChipSharp_Runtime_ClockElapsedTicks(long long start, long long end)
{
    long long frequency = ChipSharp_Runtime_ClockFrequency();
    long long difference = end - start;
    if (frequency > 0 && TICKS_PER_SECOND % frequency == 0)
    {
        return difference * (TICKS_PER_SECOND / frequency);
    }

    double ticks = (double)difference * ((double)TICKS_PER_SECOND / (double)frequency);
    if (ticks != ticks)
    {
        return 0;
    }

    if (ticks >= 9223372036854775807.0)
    {
        return 9223372036854775807LL;
    }

    if (ticks <= -9223372036854775808.0)
    {
        return -9223372036854775807LL - 1;
    }

    return (long long)ticks;
}

long long ChipSharp_Runtime_ClockTickCount64(void)
{
    time_value now = clock_now(CLOCK_MONOTONIC);
    return now.seconds * 1000 + now.nanoseconds / 1000000;
}

// ---- The time zone ---------------------------------------------------------------------------------------------------

static unsigned char zone[ZONE_BYTES];
static long zone_size;
static int zone_read; // 1 once the zone's file has been looked for (its bytes kept, none for UTC)

// A POSIX TZ rule's date: Mm.w.d ("the d-th day of the week, 0 Sunday, of the w-th week, 5 the last, of month m"),
// Jn (day n of 1-365, February 29 never counted) or n (day n of 0-365); and its time of day, in seconds.
typedef struct
{
    char kind; // 'M', 'J' or 'n'; 0 for none
    int month, week, day;
    long time;
} rule_date;

typedef struct
{
    long standard;  // the standard offset: local time minus UTC, in seconds
    long daylight;  // the daylight saving one
    int has_daylight;
    rule_date start, end;
} posix_rule;

static const char *variable(const char *name)
{
    for (char **entry = chipsharp_linux_environment; entry != 0 && *entry != 0; entry++)
    {
        const char *text = *entry;
        const char *n = name;
        while (*n != 0 && *text == *n)
        {
            text++;
            n++;
        }

        if (*n == 0 && *text == '=')
        {
            return text + 1;
        }
    }

    return 0;
}

static long read_file(const char *path, unsigned char *into, long room)
{
    long file = chipsharp_linux_syscall(SYS_OPENAT, AT_FDCWD, (long)path, O_CLOEXEC, 0, 0, 0);
    if (file < 0)
    {
        return -1;
    }

    long count = 0;
    while (count < room)
    {
        long got = chipsharp_linux_syscall(SYS_READ, file, (long)(into + count), room - count, 0, 0, 0);
        if (got == -4)
        {
            continue;
        }

        if (got <= 0)
        {
            break;
        }

        count += got;
    }

    chipsharp_linux_syscall(SYS_CLOSE, file, 0, 0, 0, 0, 0);
    return count;
}

// The zone's file, read once: TZ's, else /etc/localtime; none (UTC) when TZ is set but empty.
static void read_zone(void)
{
    zone_read = 1;
    zone_size = 0;
    const char *tz = variable("TZ");
    char path[ZONE_PATH_BYTES];
    const char *file = "/etc/localtime";
    if (tz != 0)
    {
        if (*tz == ':')
        {
            tz++;
        }

        if (*tz == 0)
        {
            return; // TZ set but empty: UTC
        }

        int at = 0;
        if (*tz != '/')
        {
            static const char folder[] = "/usr/share/zoneinfo/";
            for (const char *c = folder; *c != 0; c++)
            {
                path[at++] = *c;
            }
        }

        for (const char *c = tz; *c != 0; c++)
        {
            if (at >= ZONE_PATH_BYTES - 1)
            {
                return;
            }

            path[at++] = *c;
        }

        path[at] = 0;
        file = path;
    }

    long count = read_file(file, zone, ZONE_BYTES);
    zone_size = count >= 44 && zone[0] == 'T' && zone[1] == 'Z' && zone[2] == 'i' && zone[3] == 'f' ? count : 0;
}

static long long big_endian(const unsigned char *bytes, int count)
{
    unsigned long long value = 0;
    for (int i = 0; i < count; i++)
    {
        value = value << 8 | bytes[i];
    }

    // sign-extend from count bytes
    int shift = 64 - 8 * count;
    return (long long)(value << shift) >> shift;
}

static int is_digit(char c)
{
    return c >= '0' && c <= '9';
}

static long number(const char **text)
{
    long value = 0;
    while (is_digit(**text))
    {
        value = value * 10 + (**text - '0');
        (*text)++;
    }

    return value;
}

// "[+|-]hh[:mm[:ss]]" in seconds.
static long clock_time(const char **text)
{
    long sign = 1;
    if (**text == '+' || **text == '-')
    {
        sign = **text == '-' ? -1 : 1;
        (*text)++;
    }

    long seconds = number(text) * 3600;
    if (**text == ':')
    {
        (*text)++;
        seconds += number(text) * 60;
        if (**text == ':')
        {
            (*text)++;
            seconds += number(text);
        }
    }

    return sign * seconds;
}

// A zone's abbreviation: letters, or <...> with signs and digits too.
static void skip_name(const char **text)
{
    if (**text == '<')
    {
        while (**text != 0 && **text != '>')
        {
            (*text)++;
        }

        if (**text == '>')
        {
            (*text)++;
        }

        return;
    }

    while ((**text >= 'A' && **text <= 'Z') || (**text >= 'a' && **text <= 'z'))
    {
        (*text)++;
    }
}

static int parse_date(const char **text, rule_date *date)
{
    date->kind = 0;
    date->time = 7200; // 02:00:00 when the rule gives none
    if (**text == 'M')
    {
        (*text)++;
        date->kind = 'M';
        date->month = (int)number(text);
        if (*(*text)++ != '.')
        {
            return 0;
        }

        date->week = (int)number(text);
        if (*(*text)++ != '.')
        {
            return 0;
        }

        date->day = (int)number(text);
    }
    else if (**text == 'J')
    {
        (*text)++;
        date->kind = 'J';
        date->day = (int)number(text);
    }
    else if (is_digit(**text))
    {
        date->kind = 'n';
        date->day = (int)number(text);
    }
    else
    {
        return 0;
    }

    if (**text == '/')
    {
        (*text)++;
        date->time = clock_time(text);
    }

    return 1;
}

// A POSIX TZ rule: "std offset [dst [offset] [,start[/time],end[/time]]]"; its offsets are UTC minus local time.
static int parse_rule(const char *text, posix_rule *rule)
{
    rule->has_daylight = 0;
    skip_name(&text);
    if (*text == 0)
    {
        return 0;
    }

    rule->standard = -clock_time(&text);
    if (*text == 0 || *text == '\n')
    {
        return 1;
    }

    skip_name(&text);
    rule->has_daylight = 1;
    rule->daylight = rule->standard + 3600;
    if (*text != ',' && *text != 0 && *text != '\n')
    {
        rule->daylight = -clock_time(&text);
    }

    if (*text != ',')
    {
        // no dates: the POSIX default (the US rule of 2007) is not guessed; the standard offset stays
        rule->has_daylight = 0;
        return 1;
    }

    text++;
    if (!parse_date(&text, &rule->start) || *text++ != ',' || !parse_date(&text, &rule->end))
    {
        rule->has_daylight = 0;
    }

    return 1;
}

// Days from 1970-01-01 to the date (proleptic Gregorian): Howard Hinnant's days_from_civil.
static long long days_from_civil(long long year, int month, int day)
{
    year -= month <= 2;
    long long era = (year >= 0 ? year : year - 399) / 400;
    long long year_of_era = year - era * 400;
    long long day_of_year = (153 * (month + (month > 2 ? -3 : 9)) + 2) / 5 + day - 1;
    long long day_of_era = year_of_era * 365 + year_of_era / 4 - year_of_era / 100 + day_of_year;
    return era * 146097 + day_of_era - 719468;
}

static int leap_year(long long year)
{
    return (year % 4 == 0 && year % 100 != 0) || year % 400 == 0;
}

// The year of a Unix time (in seconds).
static long long year_of(long long seconds)
{
    long long days = seconds >= 0 ? seconds / 86400 : (seconds - 86399) / 86400;
    long long z = days + 719468;
    long long era = (z >= 0 ? z : z - 146096) / 146097;
    long long day_of_era = z - era * 146097;
    long long year_of_era = (day_of_era - day_of_era / 1460 + day_of_era / 36524 - day_of_era / 146096) / 365;
    long long day_of_year = day_of_era - (365 * year_of_era + year_of_era / 4 - year_of_era / 100);
    long long month_index = (5 * day_of_year + 2) / 153;
    long long month = month_index < 10 ? month_index + 3 : month_index - 9;
    return year_of_era + era * 400 + (month <= 2);
}

// The local time (seconds since 1970, as if UTC) at which the rule's date and time come in a year.
static long long date_in_year(const rule_date *date, long long year)
{
    long long day;
    if (date->kind == 'M')
    {
        static const int month_days[12] = {31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31};
        long long first = days_from_civil(year, date->month, 1);
        int weekday = (int)(((first % 7) + 7 + 4) % 7); // 1970-01-01 was a Thursday (4)
        int offset = (date->day - weekday + 7) % 7;
        int length = month_days[date->month - 1] + (date->month == 2 && leap_year(year));
        int mday = 1 + offset + (date->week - 1) * 7;
        while (mday > length)
        {
            mday -= 7;
        }

        day = first + mday - 1;
    }
    else if (date->kind == 'J')
    {
        day = days_from_civil(year, 1, 1) + date->day - 1 + (leap_year(year) && date->day >= 60);
    }
    else
    {
        day = days_from_civil(year, 1, 1) + date->day;
    }

    return day * 86400 + date->time;
}

// The rule's offset at a UTC time (seconds since 1970).
static long rule_offset(const posix_rule *rule, long long now)
{
    if (!rule->has_daylight)
    {
        return rule->standard;
    }

    long long year = year_of(now + rule->standard);
    long long start = date_in_year(&rule->start, year) - rule->standard; // daylight saving starts on standard time
    long long end = date_in_year(&rule->end, year) - rule->daylight;    // and ends on daylight saving time
    int daylight = start < end ? (now >= start && now < end) : !(now >= end && now < start);
    return daylight ? rule->daylight : rule->standard;
}

// The offset of the zone's file at a UTC time (seconds since 1970); 0 for none or one it cannot read.
static long zone_offset(long long now)
{
    if (!zone_read)
    {
        read_zone();
    }

    const unsigned char *data = zone;
    long size = zone_size;
    if (size < 44)
    {
        return 0;
    }

    int version = data[4];
    long long counts[6];
    for (int i = 0; i < 6; i++)
    {
        counts[i] = big_endian(data + 20 + 4 * i, 4); // isutcnt, isstdcnt, leapcnt, timecnt, typecnt, charcnt
    }

    int time_bytes = 4;
    const unsigned char *block = data + 44;
    if (version >= '2')
    {
        // the version 1 block, skipped for the second header and its 64-bit times
        long long skip = counts[3] * 5 + counts[4] * 6 + counts[5] + counts[2] * 8 + counts[1] + counts[0];
        if (44 + skip + 44 > size)
        {
            return 0;
        }

        const unsigned char *second = data + 44 + skip;
        for (int i = 0; i < 6; i++)
        {
            counts[i] = big_endian(second + 20 + 4 * i, 4);
        }

        time_bytes = 8;
        block = second + 44;
    }

    long long times = counts[3], types = counts[4];
    const unsigned char *transitions = block;
    const unsigned char *indexes = transitions + times * time_bytes;
    const unsigned char *infos = indexes + times;
    const unsigned char *end = infos + types * 6 + counts[5] + counts[2] * (time_bytes + 4) + counts[1] + counts[0];
    if (types <= 0 || end > data + size)
    {
        return 0;
    }

    long long last = times > 0 ? big_endian(transitions + (times - 1) * time_bytes, time_bytes) : 0;
    if (version >= '2' && (times == 0 || now >= last) && end + 1 < data + size && *end == '\n')
    {
        // after the last transition (or with none): the footer's rule, when there is one
        posix_rule rule;
        char footer[128];
        int at = 0;
        for (const unsigned char *c = end + 1; c < data + size && *c != '\n' && at < (int)sizeof footer - 1; c++)
        {
            footer[at++] = (char)*c;
        }

        footer[at] = 0;
        if (at > 0 && parse_rule(footer, &rule))
        {
            return rule_offset(&rule, now);
        }
    }

    // the last transition at or before now; before the first, the first standard type (or type 0)
    long long type = -1;
    for (long long i = 0; i < times; i++)
    {
        if (big_endian(transitions + i * time_bytes, time_bytes) > now)
        {
            break;
        }

        type = indexes[i];
    }

    if (type < 0)
    {
        type = 0;
        for (long long i = 0; i < types; i++)
        {
            if (infos[i * 6 + 4] == 0)
            {
                type = i;
                break;
            }
        }
    }

    return type < types ? (long)big_endian(infos + type * 6, 4) : 0;
}

long long ChipSharp_Runtime_LocalUtcOffset(void)
{
    if (clock_started)
    {
        return 0;
    }

    time_value now = clock_now(CLOCK_REALTIME);
    return (long long)zone_offset(now.seconds) * TICKS_PER_SECOND;
}

long long ChipSharp_Runtime_ClockUtcTicks(void)
{
    if (clock_started)
    {
        return clock_ticks + ChipSharp_Runtime_ClockElapsedTicks(clock_count, ChipSharp_Runtime_ClockTimestamp());
    }

    time_value now = clock_now(CLOCK_REALTIME);
    return now.seconds * TICKS_PER_SECOND + now.nanoseconds / 100 + UNIX_EPOCH_TICKS;
}

long long ChipSharp_Runtime_ClockLocalTicks(void)
{
    return ChipSharp_Runtime_ClockUtcTicks() + ChipSharp_Runtime_LocalUtcOffset();
}

void ChipSharp_Runtime_ClockStart(long long ticks)
{
    clock_ticks = ticks;
    clock_count = ChipSharp_Runtime_ClockTimestamp();
    clock_started = 1;
}

// ---- The delays: ChipSharp.Hardware.Timing.DelayMilliseconds and DelayMicroseconds ------------------------------------
//
// As on a chip and on Windows, each waits at least the time given, and not much more; 0 or less returns at once. The
// time is CLOCK_MONOTONIC's: nanosleep waits all but the last SLEEP_MARGIN_NS of it (it may wake a little late, by the
// thread's timer slack, 50 microseconds by default), then the clock is read until the time is up.

#define SLEEP_MARGIN_NS 1000000LL

static void delay(int count, long long nanoseconds_each)
{
    if (count <= 0)
    {
        return;
    }

    long long end = ChipSharp_Runtime_ClockTimestamp() + (long long)count * nanoseconds_each;
    for (;;)
    {
        long long now = ChipSharp_Runtime_ClockTimestamp();
        if (now >= end)
        {
            return;
        }

        long long left = end - now;
        if (left > SLEEP_MARGIN_NS)
        {
            long long sleep = left - SLEEP_MARGIN_NS;
            time_value wait = {sleep / NANOSECONDS_PER_SECOND, sleep % NANOSECONDS_PER_SECOND};
            chipsharp_linux_syscall(SYS_NANOSLEEP, (long)&wait, 0, 0, 0, 0, 0);
        }
    }
}

void ChipSharp_Runtime_DelayMilliseconds(int milliseconds)
{
    delay(milliseconds, 1000000LL);
}

void ChipSharp_Runtime_DelayMicroseconds(int microseconds)
{
    delay(microseconds, 1000LL);
}
