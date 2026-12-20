// ChipSharp runtime for Windows x64 programs: the Bluetooth LE radio of the PC's stand-in (ChipSharp.Hardware.Ble and
// BleSerial, the target's "ble" capability). A PC program has no radio of its own: this is the port of the shared core
// (src/ChipSharp.Runtime.Shared/chipsharp_ble.c, whose top says what a port is) to a phone that a script plays, with a
// trace of what the radio and the phone did. Tests run a program with a script and read its trace
// (tests/ChipSharp.Tests/Library/BleHostTests.cs, whose first comment is the whole format; docs/hardware/ble.md).
//
// Freestanding: no headers and no C runtime; the target's "link.imports" lists the kernel32 functions. No heap: the
// script, the line being written and the table are static.
//
// Two environment variables, read at the program's first call of a member of Ble or BleSerial:
//   CHIPSHARP_BLE_SCRIPT  the phone's script, a text file (at most SCRIPT_BYTES), read whole and checked then: a line
//                         that is not a step stops the program (FormatException). Not set: no phone, so Ble.Start
//                         advertises to nobody and Ble.IsConnected stays false
//   CHIPSHARP_BLE_TRACE   the trace, a text file made anew (or emptied), each line written as it happens. Not set: no
//                         trace, and no file anywhere
//
// The clock is the stand-in's own, in milliseconds, 0 at the start: each poll (chipsharp_ble_port_poll, which the
// core calls from each member that asks without waiting) moves it 1 ms on and then lets the phone take the steps whose
// time has come, so the same program with the same script gives the same trace however busy the PC is.
//
// The script: "<ms> <step> [arguments]" a line, the words split by spaces (or tabs); LF or CR LF; an empty line, or one
// that starts with #, is skipped; a UTF-8 byte order mark is skipped. The steps, each at its time or after it, in order
// (a connect that waits holds back those after it): connect, disconnect, subscribe <uuid>, unsubscribe <uuid>,
// write <uuid> [bytes], read <uuid>, end. The phone refuses what a stack would refuse, and the trace says why:
// "refused (not connected)", "(not in the table)", "(not readable)", "(not writable)", "(no notifications)",
// "(too long, max <m>)".
//
// The trace: "<ms> <event>" a line, UTF-8, LF. What the chip does: service, characteristic, advertise beacon,
// advertise connectable, value, notify, stop, end; what the phone does: "phone " and its step, with the value it read,
// and " refused (...)" when it was.

typedef void *HANDLE;
typedef unsigned long DWORD;
typedef int BOOL;
typedef __WCHAR_TYPE__ WCHAR;
typedef __UINT8_TYPE__ u8;
typedef __INT32_TYPE__ s32;

#define GENERIC_READ 0x80000000u
#define GENERIC_WRITE 0x40000000u
#define FILE_SHARE_READ 0x1u
#define FILE_SHARE_WRITE 0x2u
#define FILE_SHARE_DELETE 0x4u
#define CREATE_ALWAYS 2u
#define OPEN_EXISTING 3u
#define FILE_ATTRIBUTE_NORMAL 0x80u
#define INVALID_HANDLE_VALUE ((HANDLE)(long long)-1)

__declspec(dllimport) DWORD __stdcall GetEnvironmentVariableW(const WCHAR *name, WCHAR *buffer, DWORD size);
__declspec(dllimport) HANDLE __stdcall CreateFileW(const WCHAR *name, DWORD access, DWORD share, void *security,
                                                   DWORD creation, DWORD flags, HANDLE template_file);
__declspec(dllimport) BOOL __stdcall ReadFile(HANDLE file, void *buffer, DWORD count, DWORD *read, void *overlapped);
__declspec(dllimport) BOOL __stdcall WriteFile(HANDLE file, const void *buffer, DWORD count, DWORD *written,
                                               void *overlapped);
__declspec(dllimport) BOOL __stdcall CloseHandle(HANDLE handle);
__declspec(dllimport) __declspec(noreturn) void __stdcall ExitProcess(unsigned int code);

__declspec(noreturn) void chipsharp_fail(const char *message);

// The shared core's functions for its port (chipsharp_ble.c).
void chipsharp_ble_connected(void);
void chipsharp_ble_disconnected(void);
void chipsharp_ble_subscribed(s32 index, s32 on);
void chipsharp_ble_written(s32 index, const u8 *data, s32 count);
s32 chipsharp_ble_value(s32 index, u8 *data);
const u8 *chipsharp_ble_uuid(s32 index, s32 *count);

#define CHIPSHARP_BLE_RX (-1)
#define CHIPSHARP_BLE_TX (-2)
#define ACCESS_READ 1
#define ACCESS_WRITE 2
#define ACCESS_NOTIFY 4

// The longest script: a megabyte (about 50,000 steps), in .bss, which Windows gives a page at a time when it is used.
#define SCRIPT_BYTES (1u << 20)
// The most bytes a write of the script has: the most an attribute's value has (Bluetooth Core Specification v5.4,
// Vol 3, Part F, 3.2.9: 512 octets); the phone refuses one longer than the characteristic's maxLength.
#define STEP_BYTES 512
// A trace line: the longest is a refused write of STEP_BYTES bytes.
#define LINE_BYTES 2048u
// The longest path an environment variable holds, in UTF-16 code units with its 0.
#define PATH_UNITS 32768u
// The program's characteristics and BleSerial's two: as many as the core's table has, and more.
#define TABLE_SLOTS 64

typedef enum
{
    STEP_CONNECT,
    STEP_DISCONNECT,
    STEP_SUBSCRIBE,
    STEP_UNSUBSCRIBE,
    STEP_WRITE,
    STEP_READ,
    STEP_END,
} step_kind;

typedef struct
{
    unsigned long long time;
    step_kind kind;
    u8 uuid[16];
    s32 uuid_count;
    u8 bytes[STEP_BYTES];
    s32 count;
} step;

// A characteristic of the table, as the core gave it (chipsharp_ble_port_characteristic): the phone's view.
typedef struct
{
    s32 index;
    u8 uuid[16];
    s32 uuid_count;
    s32 access;
    s32 max_length;
} slot;

static unsigned long long now;       // the stand-in's clock, ms
static HANDLE trace = 0;             // the trace file, or 0 for none

static char script[SCRIPT_BYTES];
static unsigned int script_count;    // bytes of it; 0 with no script
static unsigned int script_at;       // the start of the next line to read
static unsigned int script_line;     // that line's number, from 1
static step pending;                 // the next step, read but not taken
static int has_pending;

static int advertising;              // 0 none, 1 a beacon, 2 connectable
static int phone;                    // a phone is connected
static u8 advertised_name[26];       // what was advertised last, to advertise again after a disconnect
static s32 advertised_name_count;
static u8 advertised_data[31];
static s32 advertised_data_count;

static slot table[TABLE_SLOTS];
static int table_count;

static WCHAR path[PATH_UNITS];

// ---- Text ------------------------------------------------------------------------------------------------------------

typedef struct
{
    char text[LINE_BYTES + 1];
    unsigned int count;
} line;

static void put(line *l, const char *text)
{
    while (*text != 0 && l->count < LINE_BYTES)
    {
        l->text[l->count++] = *text++;
    }
}

static void put_bytes(line *l, const u8 *bytes, s32 count)
{
    for (s32 i = 0; i < count && l->count < LINE_BYTES; i++)
    {
        l->text[l->count++] = (char)bytes[i];
    }
}

static void put_number(line *l, unsigned long long number)
{
    char digits[20];
    int n = 0;
    do
    {
        digits[n++] = (char)('0' + number % 10u);
        number /= 10u;
    } while (number != 0);

    while (n > 0 && l->count < LINE_BYTES)
    {
        l->text[l->count++] = digits[--n];
    }
}

static void put_hex(line *l, u8 byte)
{
    static const char digits[] = "0123456789ABCDEF";
    char pair[3] = { digits[byte >> 4], digits[byte & 15u], 0 };
    put(l, pair);
}

// " XX XX ...": each byte after a space.
static void put_hex_bytes(line *l, const u8 *bytes, s32 count)
{
    for (s32 i = 0; i < count; i++)
    {
        put(l, " ");
        put_hex(l, bytes[i]);
    }
}

// A UUID as Bluetooth writes it: "180F", or "6E400001-B5A3-F393-E0A9-E50E24DCCA9E" (its bytes come least significant
// first).
static void put_uuid(line *l, const u8 *uuid, s32 count)
{
    for (s32 i = count - 1; i >= 0; i--)
    {
        put_hex(l, uuid[i]);
        if (count == 16 && (i == 12 || i == 10 || i == 8 || i == 6))
        {
            put(l, "-");
        }
    }
}

// A path as UTF-8 (a lone surrogate as U+FFFD).
static void put_path(line *l, const WCHAR *text)
{
    for (unsigned int i = 0; text[i] != 0; i++)
    {
        unsigned int c = text[i];
        if (c >= 0xD800u && c < 0xDC00u && text[i + 1] >= 0xDC00u && text[i + 1] < 0xE000u)
        {
            c = 0x10000u + ((c - 0xD800u) << 10) + (text[i + 1] - 0xDC00u);
            i++;
        }
        else if (c >= 0xD800u && c < 0xE000u)
        {
            c = 0xFFFDu;
        }

        u8 bytes[4];
        s32 n = 0;
        if (c < 0x80u)
        {
            bytes[n++] = (u8)c;
        }
        else if (c < 0x800u)
        {
            bytes[n++] = (u8)(0xC0u | (c >> 6));
            bytes[n++] = (u8)(0x80u | (c & 0x3Fu));
        }
        else if (c < 0x10000u)
        {
            bytes[n++] = (u8)(0xE0u | (c >> 12));
            bytes[n++] = (u8)(0x80u | ((c >> 6) & 0x3Fu));
            bytes[n++] = (u8)(0x80u | (c & 0x3Fu));
        }
        else
        {
            bytes[n++] = (u8)(0xF0u | (c >> 18));
            bytes[n++] = (u8)(0x80u | ((c >> 12) & 0x3Fu));
            bytes[n++] = (u8)(0x80u | ((c >> 6) & 0x3Fu));
            bytes[n++] = (u8)(0x80u | (c & 0x3Fu));
        }

        put_bytes(l, bytes, n);
    }
}

__declspec(noreturn) static void stop(line *l)
{
    l->text[l->count] = 0;
    chipsharp_fail(l->text);
}

// ---- The trace -------------------------------------------------------------------------------------------------------

static line traced;

// Starts a trace line with the clock's time; false with no trace (nothing to write, so nothing to put together).
static int trace_start(void)
{
    if (trace == 0)
    {
        return 0;
    }

    traced.count = 0;
    put_number(&traced, now);
    put(&traced, " ");
    return 1;
}

static void trace_end(void)
{
    put(&traced, "\n");
    const char *text = traced.text;
    DWORD count = traced.count;
    while (count > 0)
    {
        DWORD written = 0;
        if (!WriteFile(trace, text, count, &written, 0) || written == 0)
        {
            return; // the trace cannot be written further: the program goes on without it
        }

        text += written;
        count -= written;
    }
}

static void trace_text(const char *text)
{
    if (trace_start())
    {
        put(&traced, text);
        trace_end();
    }
}

// "<what> <uuid> XX XX ...", e.g. "value 2A19 2A".
static void trace_bytes(const char *what, const u8 *uuid, s32 uuid_count, const u8 *bytes, s32 count)
{
    if (trace_start())
    {
        put(&traced, what);
        put(&traced, " ");
        put_uuid(&traced, uuid, uuid_count);
        put_hex_bytes(&traced, bytes, count);
        trace_end();
    }
}

static void trace_index(const char *what, s32 index, const u8 *bytes, s32 count)
{
    s32 uuid_count = 0;
    const u8 *uuid = chipsharp_ble_uuid(index, &uuid_count);
    trace_bytes(what, uuid, uuid_count, bytes, count);
}

// A step of the phone, as it was taken ("phone write 2A1A 4F 4B") or refused ("... refused (not writable)").
static void trace_step(const step *s, const char *refused)
{
    static const char *const names[] = { "phone connect", "phone disconnect", "phone subscribe", "phone unsubscribe",
                                         "phone write", "phone read", "end" };
    if (!trace_start())
    {
        return;
    }

    put(&traced, names[s->kind]);
    if (s->kind != STEP_CONNECT && s->kind != STEP_DISCONNECT && s->kind != STEP_END)
    {
        put(&traced, " ");
        put_uuid(&traced, s->uuid, s->uuid_count);
    }

    if (s->kind == STEP_WRITE)
    {
        put_hex_bytes(&traced, s->bytes, s->count);
    }

    if (refused != 0)
    {
        put(&traced, " refused (");
        put(&traced, refused);
        put(&traced, ")");
    }

    trace_end();
}

static void trace_advertise(void)
{
    if (trace_start())
    {
        put(&traced, advertising == 2 ? "advertise connectable \"" : "advertise beacon \"");
        put_bytes(&traced, advertised_name, advertised_name_count);
        put(&traced, "\"");
        put_hex_bytes(&traced, advertised_data, advertised_data_count);
        trace_end();
    }
}

// ---- The script ------------------------------------------------------------------------------------------------------

static int is_space(char c)
{
    return c == ' ' || c == '\t';
}

static int hex_digit(char c)
{
    return c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
}

static int same_word(const char *word, unsigned int count, const char *text)
{
    unsigned int i = 0;
    while (i < count && text[i] != 0 && word[i] == text[i])
    {
        i++;
    }

    return i == count && text[i] == 0;
}

// A UUID as Ble.Characteristic takes it, into uuid as Bluetooth sends it (the least significant byte first): its
// length, 2 or 16; 0 for any other text.
static s32 parse_uuid(const char *word, unsigned int count, u8 *uuid)
{
    if (count == 4)
    {
        int value = 0;
        for (unsigned int i = 0; i < 4; i++)
        {
            int digit = hex_digit(word[i]);
            if (digit < 0)
            {
                return 0;
            }

            value = value << 4 | digit;
        }

        uuid[0] = (u8)value;
        uuid[1] = (u8)(value >> 8);
        return 2;
    }

    if (count != 36)
    {
        return 0;
    }

    int nibbles = 0;
    for (unsigned int i = 0; i < 36; i++)
    {
        if (i == 8 || i == 13 || i == 18 || i == 23)
        {
            if (word[i] != '-')
            {
                return 0;
            }

            continue;
        }

        int digit = hex_digit(word[i]);
        if (digit < 0)
        {
            return 0;
        }

        int at = 15 - nibbles / 2;
        uuid[at] = (u8)(nibbles % 2 == 0 ? digit << 4 : uuid[at] | digit);
        nibbles++;
    }

    return 16;
}

// The words of a line, at most a few: where each starts and how long it is.
#define WORDS 4

typedef struct
{
    const char *start[WORDS];
    unsigned int count[WORDS];
    unsigned int words;  // as many as there are, though only WORDS are kept
    const char *rest;    // the text from the fourth word on (a write's bytes)
    unsigned int rest_count;
} words;

static void split(const char *text, unsigned int count, words *w)
{
    w->words = 0;
    w->rest = text + count;
    w->rest_count = 0;
    unsigned int i = 0;
    for (;;)
    {
        while (i < count && is_space(text[i]))
        {
            i++;
        }

        if (i == count)
        {
            return;
        }

        unsigned int start = i;
        while (i < count && !is_space(text[i]))
        {
            i++;
        }

        if (w->words < WORDS)
        {
            w->start[w->words] = text + start;
            w->count[w->words] = i - start;
        }

        if (w->words == 3)
        {
            w->rest = text + start;
            w->rest_count = count - start;
        }

        w->words++;
    }
}

// Puts the reason a line is not a step, e.g. "\"subscrbe\" is none of ...", and returns 0; or reads the step and
// returns 1.
static int parse_step(const char *text, unsigned int count, step *s, line *why)
{
    words w;
    split(text, count, &w);

    // the time: a whole number of milliseconds, from 1
    unsigned long long time = 0;
    if (w.count[0] > 18)
    {
        put(why, "its time is not a whole number of milliseconds from 1");
        return 0;
    }

    for (unsigned int i = 0; i < w.count[0]; i++)
    {
        char c = w.start[0][i];
        if (c < '0' || c > '9')
        {
            put(why, "it does not start with a time, a whole number of milliseconds from 1");
            return 0;
        }

        time = time * 10u + (unsigned int)(c - '0');
    }

    if (time == 0)
    {
        put(why, "its time is not a whole number of milliseconds from 1");
        return 0;
    }

    if (w.words < 2)
    {
        put(why, "it has a time and no step");
        return 0;
    }

    static const char *const steps[] = { "connect", "disconnect", "subscribe", "unsubscribe", "write", "read", "end" };
    int kind = 0;
    while (kind < 7 && !same_word(w.start[1], w.count[1], steps[kind]))
    {
        kind++;
    }

    if (kind == 7)
    {
        put(why, "there is no step \"");
        put_bytes(why, (const u8 *)w.start[1], (s32)(w.count[1] < 40 ? w.count[1] : 40));
        put(why, "\" (the steps are connect, disconnect, subscribe, unsubscribe, write, read and end)");
        return 0;
    }

    s->time = time;
    s->kind = (step_kind)kind;
    s->uuid_count = 0;
    s->count = 0;
    if (kind == STEP_CONNECT || kind == STEP_DISCONNECT || kind == STEP_END)
    {
        if (w.words > 2)
        {
            put(why, steps[kind]);
            put(why, " takes nothing after it");
            return 0;
        }

        return 1;
    }

    if (w.words < 3 || (s->uuid_count = parse_uuid(w.start[2], w.count[2], s->uuid)) == 0)
    {
        put(why, steps[kind]);
        put(why, " takes a UUID: 4 hex digits, or 32 in the form 8-4-4-4-12");
        return 0;
    }

    if (kind != STEP_WRITE)
    {
        if (w.words > 3)
        {
            put(why, steps[kind]);
            put(why, " takes nothing after its UUID");
            return 0;
        }

        return 1;
    }

    // a write's bytes: two hex digits each
    unsigned int i = 0;
    while (i < w.rest_count)
    {
        while (i < w.rest_count && is_space(w.rest[i]))
        {
            i++;
        }

        if (i == w.rest_count)
        {
            break;
        }

        unsigned int start = i;
        while (i < w.rest_count && !is_space(w.rest[i]))
        {
            i++;
        }

        int high = hex_digit(w.rest[start]);
        int low = i - start == 2 ? hex_digit(w.rest[start + 1]) : -1;
        if (high < 0 || low < 0)
        {
            put(why, "\"");
            put_bytes(why, (const u8 *)w.rest + start, (s32)(i - start < 40 ? i - start : 40));
            put(why, "\" is not a byte: a byte is two hex digits");
            return 0;
        }

        if (s->count == STEP_BYTES)
        {
            put(why, "a write has at most 512 bytes, the most an attribute's value has");
            return 0;
        }

        s->bytes[s->count++] = (u8)(high << 4 | low);
    }

    return 1;
}

// The next line of the script from script_at on: where it starts and how long it is (without its LF or CR LF); 0 at
// the script's end.
static int next_line(const char **text, unsigned int *count)
{
    if (script_at >= script_count)
    {
        return 0;
    }

    unsigned int start = script_at;
    unsigned int end = start;
    while (end < script_count && script[end] != '\n')
    {
        end++;
    }

    script_at = end < script_count ? end + 1 : end;
    script_line++;
    if (end > start && script[end - 1] == '\r')
    {
        end--;
    }

    *text = script + start;
    *count = end - start;
    return 1;
}

// True for a line that is no step: empty, all spaces, or a comment (#).
static int skipped(const char *text, unsigned int count)
{
    unsigned int i = 0;
    while (i < count && is_space(text[i]))
    {
        i++;
    }

    return i == count || text[i] == '#';
}

// The next step of the script into pending; 0 when no step is left.
static int read_step(void)
{
    const char *text;
    unsigned int count;
    while (next_line(&text, &count))
    {
        if (!skipped(text, count))
        {
            line why;
            why.count = 0;
            parse_step(text, count, &pending, &why); // checked when the script was read
            return 1;
        }
    }

    return 0;
}

__declspec(noreturn) static void bad_line(unsigned int number, const char *text, unsigned int count, line *why)
{
    line message;
    message.count = 0;
    put(&message, "System.FormatException: Line ");
    put_number(&message, number);
    put(&message, " of the Bluetooth LE phone's script (CHIPSHARP_BLE_SCRIPT), \"");
    put_bytes(&message, (const u8 *)text, (s32)(count < 300 ? count : 300));
    put(&message, count < 300 ? "\", is not a step: " : "...\", is not a step: ");
    why->text[why->count] = 0;
    put(&message, why->text);
    put(&message, ".");
    stop(&message);
}

// Every line checked: the first that is not a step stops the program.
static void check_script(void)
{
    unsigned long long before = 0;
    const char *text;
    unsigned int count;
    script_at = script_count >= 3 && (u8)script[0] == 0xEF && (u8)script[1] == 0xBB && (u8)script[2] == 0xBF ? 3 : 0;
    script_line = 0;
    while (next_line(&text, &count))
    {
        if (skipped(text, count))
        {
            continue;
        }

        line why;
        why.count = 0;
        step s;
        if (!parse_step(text, count, &s, &why))
        {
            bad_line(script_line, text, count, &why);
        }

        if (s.time < before)
        {
            put(&why, "its time is before the step above's: the steps go in order");
            bad_line(script_line, text, count, &why);
        }

        before = s.time;
    }

    script_at = script_count >= 3 && (u8)script[0] == 0xEF && (u8)script[1] == 0xBB && (u8)script[2] == 0xBF ? 3 : 0;
    script_line = 0;
}

// The value of an environment variable into path; 0 when it is not set (or empty, or longer than a path).
static int variable(const WCHAR *name)
{
    DWORD units = GetEnvironmentVariableW(name, path, PATH_UNITS);
    return units > 0 && units < PATH_UNITS;
}

__declspec(noreturn) static void file_failure(const char *what, const char *after)
{
    line message;
    message.count = 0;
    put(&message, "System.IO.IOException: ");
    put(&message, what);
    put(&message, ", '");
    put_path(&message, path);
    put(&message, "', ");
    put(&message, after);
    stop(&message);
}

// ---- The phone -------------------------------------------------------------------------------------------------------

// The characteristic of the table with this UUID, or 0.
static const slot *find(const u8 *uuid, s32 count)
{
    for (int i = 0; i < table_count; i++)
    {
        int same = table[i].uuid_count == count;
        for (s32 b = 0; same && b < count; b++)
        {
            same = table[i].uuid[b] == uuid[b];
        }

        if (same)
        {
            return &table[i];
        }
    }

    return 0;
}

// Takes the step s; false when it has to wait (a connect while the chip does not advertise connectable).
static int take(const step *s)
{
    if (s->kind == STEP_CONNECT)
    {
        if (advertising != 2 || phone)
        {
            return 0;
        }

        advertising = 0;
        phone = 1;
        trace_step(s, 0);
        chipsharp_ble_connected();
        return 1;
    }

    if (s->kind == STEP_END)
    {
        trace_step(s, 0);
        ExitProcess(0);
    }

    if (!phone)
    {
        trace_step(s, "not connected");
        return 1;
    }

    if (s->kind == STEP_DISCONNECT)
    {
        phone = 0;
        trace_step(s, 0);
        chipsharp_ble_disconnected();
        advertising = 2; // the chip advertises again on its own
        trace_advertise();
        return 1;
    }

    const slot *c = find(s->uuid, s->uuid_count);
    if (c == 0)
    {
        trace_step(s, "not in the table");
        return 1;
    }

    if (s->kind == STEP_READ)
    {
        if ((c->access & ACCESS_READ) == 0)
        {
            trace_step(s, "not readable");
            return 1;
        }

        u8 value[20];
        s32 count = chipsharp_ble_value(c->index, value);
        if (trace_start())
        {
            put(&traced, "phone read ");
            put_uuid(&traced, s->uuid, s->uuid_count);
            put_hex_bytes(&traced, value, count);
            trace_end();
        }

        return 1;
    }

    if (s->kind == STEP_WRITE)
    {
        if ((c->access & ACCESS_WRITE) == 0)
        {
            trace_step(s, "not writable");
        }
        else if (s->count > c->max_length)
        {
            line why;
            why.count = 0;
            put(&why, "too long, max ");
            put_number(&why, (unsigned long long)c->max_length);
            why.text[why.count] = 0;
            trace_step(s, why.text);
        }
        else
        {
            trace_step(s, 0);
            chipsharp_ble_written(c->index, s->bytes, s->count);
        }

        return 1;
    }

    // subscribe, unsubscribe
    if ((c->access & ACCESS_NOTIFY) == 0)
    {
        trace_step(s, "no notifications");
        return 1;
    }

    trace_step(s, 0);
    chipsharp_ble_subscribed(c->index, s->kind == STEP_SUBSCRIBE);
    return 1;
}

// ---- The port (see chipsharp_ble.c) ----------------------------------------------------------------------------------

void chipsharp_ble_port_begin(void)
{
    if (variable(L"CHIPSHARP_BLE_TRACE"))
    {
        trace = CreateFileW(path, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_DELETE, 0, CREATE_ALWAYS,
                            FILE_ATTRIBUTE_NORMAL, 0);
        if (trace == INVALID_HANDLE_VALUE)
        {
            trace = 0;
            file_failure("The Bluetooth LE trace (CHIPSHARP_BLE_TRACE)", "cannot be written.");
        }
    }

    if (variable(L"CHIPSHARP_BLE_SCRIPT"))
    {
        HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, 0,
                                  OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, 0);
        if (file == INVALID_HANDLE_VALUE)
        {
            file_failure("The Bluetooth LE phone's script (CHIPSHARP_BLE_SCRIPT)", "cannot be read.");
        }

        for (;;)
        {
            DWORD got = 0;
            char more = 0;
            int full = script_count == SCRIPT_BYTES;
            if (!ReadFile(file, full ? &more : script + script_count, full ? 1u : SCRIPT_BYTES - script_count, &got, 0))
            {
                CloseHandle(file);
                file_failure("The Bluetooth LE phone's script (CHIPSHARP_BLE_SCRIPT)", "cannot be read.");
            }

            if (got == 0)
            {
                break;
            }

            if (full)
            {
                CloseHandle(file);
                file_failure("The Bluetooth LE phone's script (CHIPSHARP_BLE_SCRIPT)",
                             "has more than a megabyte (1048576 bytes).");
            }

            script_count += got;
        }

        CloseHandle(file);
        check_script();
    }
}

void chipsharp_ble_port_poll(void)
{
    now++;
    for (;;)
    {
        if (!has_pending)
        {
            has_pending = read_step();
            if (!has_pending)
            {
                return;
            }
        }

        if (pending.time > now || !take(&pending))
        {
            return;
        }

        has_pending = 0;
    }
}

void chipsharp_ble_port_service(const u8 *uuid, s32 uuid_count)
{
    // the table comes again each time the radio starts, the same: the phone's view of it from the first time
    if (trace_start())
    {
        put(&traced, "service ");
        put_uuid(&traced, uuid, uuid_count);
        trace_end();
    }
}

void chipsharp_ble_port_characteristic(s32 index, const u8 *uuid, s32 uuid_count, s32 access, s32 max_length)
{
    if (find(uuid, uuid_count) == 0 && table_count < TABLE_SLOTS)
    {
        slot *c = &table[table_count++];
        c->index = index;
        for (s32 i = 0; i < uuid_count; i++)
        {
            c->uuid[i] = uuid[i];
        }

        c->uuid_count = uuid_count;
        c->access = access;
        c->max_length = max_length;
    }

    if (trace_start())
    {
        put(&traced, "characteristic ");
        if (index == CHIPSHARP_BLE_RX || index == CHIPSHARP_BLE_TX)
        {
            put(&traced, index == CHIPSHARP_BLE_RX ? "rx" : "tx");
        }
        else
        {
            put_number(&traced, (unsigned long long)index);
        }

        put(&traced, " ");
        put_uuid(&traced, uuid, uuid_count);
        const char *comma = " ";
        if (access & ACCESS_READ)
        {
            put(&traced, comma);
            put(&traced, "read");
            comma = ",";
        }

        if (access & ACCESS_WRITE)
        {
            put(&traced, comma);
            put(&traced, "write");
            comma = ",";
        }

        if (access & ACCESS_NOTIFY)
        {
            put(&traced, comma);
            put(&traced, "notify");
        }

        put(&traced, " max ");
        put_number(&traced, (unsigned long long)max_length);
        trace_end();
    }
}

void chipsharp_ble_port_advertise(s32 connectable, const u8 *name, s32 name_count, const u8 *data, s32 data_count)
{
    advertised_name_count = name_count <= 26 ? name_count : 26;
    for (s32 i = 0; i < advertised_name_count; i++)
    {
        advertised_name[i] = name[i];
    }

    advertised_data_count = data_count <= 31 ? data_count : 31;
    for (s32 i = 0; i < advertised_data_count; i++)
    {
        advertised_data[i] = data[i];
    }

    advertising = connectable ? 2 : 1;
    trace_advertise();
}

void chipsharp_ble_port_value(s32 index, const u8 *data, s32 count)
{
    trace_index("value", index, data, count);
}

void chipsharp_ble_port_notify(s32 index, const u8 *data, s32 count)
{
    trace_index("notify", index, data, count);
}

void chipsharp_ble_port_flush(void)
{
    // a notification is in the trace when it is given: nothing waits
}

void chipsharp_ble_port_stop(void)
{
    advertising = 0;
    phone = 0;
    trace_text("stop");
}

void chipsharp_ble_port_lock(void)
{
    // one thread: the phone's steps run inside the program's own calls
}

void chipsharp_ble_port_unlock(void)
{
}
