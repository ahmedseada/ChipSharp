// ChipSharp runtime for Windows x64 programs: the Zigbee radio of the PC's stand-in (ChipSharp.Hardware's Zigbee, the target's
// "zigbee" capability). A PC has no IEEE 802.15.4 radio: this is the port of the shared core
// (src/ChipSharp.Runtime.Shared/chipsharp_zigbee.c, whose top says what a port is) to a network that a script plays, with a
// trace of what the program and the network did, as the Thread, Bluetooth LE and ESP-NOW stand-ins have them
// (docs/hardware/zigbee.md, "On the PC"). Nothing is on the air. The linux-x64 runtime compiles this same file.
//
// Freestanding: no headers and no C runtime; the target's "link.imports" lists the kernel32 functions. No heap: the script
// and the line being written are static.
//
// Two environment variables, read at the program's first call of a member of Zigbee other than AddDevice and Error:
//   CHIPSHARP_ZIGBEE_SCRIPT  the network's script, a text file (at most SCRIPT_BYTES), read whole and checked then: a line
//                            that is not a step stops the program (FormatException). Not set: no network in reach, so Join
//                            finds none
//   CHIPSHARP_ZIGBEE_TRACE   the trace, a text file made anew (or emptied), each line written as it happens; opened after the
//                            script was read and found good, and never the script itself. Not set: no trace, and no file
//
// The clock is the stand-in's own, in milliseconds, 0 at the start. State, IsConnected and TryReadChange each move it 1 ms on,
// let the network take the steps whose time has come and then answer; Join and JoinWithCode do the same again and again while
// they wait, so a wait of a minute is over at once. Nothing else moves it (not the PC's clock, not Timing's delays): the same
// program with the same script gives the same trace however busy the PC is.
//
// The script: "<ms> <step> [arguments]" a line, the words split by spaces (or tabs); LF or CR LF; an empty line, or one that
// starts with #, is skipped; a UTF-8 byte order mark is skipped. The times go up, from 0; those at 0 are taken at once. The
// steps:
//   keep                       only at 0: the board keeps a network from an earlier run, as after a restart
//   up                         the network is in reach from then on
//   down                       it is not any more: an end device looks for it again, a router stays as it is
//   open                       it lets in new devices, with no code
//   close                      it does not any more
//   accept <code>              it knows this install code, and lets in the board that has it
//   set <device> <value> <n>   it changes a value of this board's device: onoff to 0 or 1, or level to 0 to 254
//   read <device> <value>      it reads a value of this board's device, onoff, level or temperature, which the trace shows
//   remove                     it removes the board, which keeps no network then
//   end                        the program ends there, exit code 0
//
// The trace: "<ms> <event>" a line, UTF-8, LF. What the program does: device <n> <kind> (each, when the radio first starts),
// join as a sleepy end device|an end device|a router, with " with a code of <n> digits" for JoinWithCode, leave, forget,
// report <device> <value> <n>, with " kept (not connected)" when the board was not; what comes of it: state
// off|searching|connected; what the network does: "network " and the step (a code as its number of digits), a read with
// " is <n>" or " is unknown", and " dropped (not connected)" or " refused (the device has no such value)" when it was; network
// took the code, network refused the code; end. A code never shows, only its length.

typedef void *HANDLE;
typedef unsigned long DWORD;
typedef int BOOL;
typedef __WCHAR_TYPE__ WCHAR;
typedef __UINT8_TYPE__ u8;
typedef __INT32_TYPE__ s32;
typedef __UINT32_TYPE__ u32;

#define GENERIC_READ 0x80000000u
#define GENERIC_WRITE 0x40000000u
#define FILE_SHARE_READ 0x1u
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

// The shared core's functions for its port (chipsharp_zigbee.c).
s32 chipsharp_zigbee_is_code(const u8 *code, s32 count);
s32 chipsharp_zigbee_device_count(void);
s32 chipsharp_zigbee_kind(s32 device);
s32 chipsharp_zigbee_has(s32 device, s32 attribute);
s32 chipsharp_zigbee_value(s32 device, s32 attribute);
void chipsharp_zigbee_changed(s32 state);
void chipsharp_zigbee_refused(void);
void chipsharp_zigbee_set(s32 device, s32 attribute, s32 value);

// ZigbeeState's numbers, ZigbeeRole's and ZigbeeAttribute's.
#define STATE_OFF 0
#define STATE_SEARCHING 1
#define STATE_CONNECTED 2
#define ROLE_ROUTER 2
#define ATTRIBUTE_ON_OFF 0
#define ATTRIBUTE_LEVEL 1
#define ATTRIBUTES 3
#define VALUE_UNKNOWN (-32768)

// The longest install code, its checksum with it, and the most devices and the brightest level (chipsharp_zigbee.c).
#define CODE_BYTES 18
#define LAST_DEVICE 8
#define LEVEL_MAXIMUM 254
// The longest script: a megabyte, in .bss, which Windows gives a page at a time when it is used.
#define SCRIPT_BYTES (1u << 20)
// A line of the trace, or a message: the longest is a failure with a path or a script's line in it.
#define LINE_BYTES 1024u
// The longest path an environment variable holds, in UTF-16 code units with its 0.
#define PATH_UNITS 32768u
// How much of a path or a script's line a message shows (chipsharp_fail prints 900 bytes).
#define SHOWN_BYTES 300u

typedef enum
{
    STEP_KEEP,
    STEP_UP,
    STEP_DOWN,
    STEP_OPEN,
    STEP_CLOSE,
    STEP_ACCEPT,
    STEP_SET,
    STEP_READ,
    STEP_REMOVE,
    STEP_END,
    STEPS,
} step_kind;

typedef struct
{
    unsigned long long time;
    step_kind kind;
    s32 device;               // set and read: which, of which attribute, and set's value
    s32 attribute;
    s32 value;
    u8 code[CODE_BYTES];      // accept's, the checksum with it
    s32 code_count;
} step;

static unsigned long long now;       // the stand-in's clock, ms
static HANDLE trace = 0;             // the trace file, or 0 for none

static char script[SCRIPT_BYTES];
static unsigned int script_count;    // bytes of it; 0 with no script
static unsigned int script_at;       // the start of the next line to read
static unsigned int script_line;     // that line's number, from 1
static step pending;                 // the next step, read but not taken
static int has_pending;

static s32 state;                    // whether this board is in the network
static s32 role;                     // the program's last Join's
static int looking;                  // the radio is on
static int listed;                   // the trace has the board's devices
static int kept;                     // the board keeps a network
static int in_reach;                 // the script's network
static int is_open;                  // it lets in who has no code
static u8 asked_code[CODE_BYTES];    // the program's JoinWithCode's
static s32 asked_count;              // 0 without a code
static u8 accepted_code[CODE_BYTES];
static s32 accepted_count;           // 0: the network knows no code

static WCHAR path[PATH_UNITS];
static WCHAR script_path[PATH_UNITS];

// This board's address: a locally administered one (the second lowest bit of its first byte), no maker's, then "CSHARP" and 1.
static const u8 own_address[8] = { 2, 'C', 'S', 'H', 'A', 'R', 'P', 1 };

// ---- Text ------------------------------------------------------------------------------------------------------------

typedef struct
{
    char text[LINE_BYTES + 1];
    unsigned int count;
} line;

static void put_char(line *l, char c)
{
    if (l->count < LINE_BYTES)
    {
        l->text[l->count++] = c;
    }
}

static void put(line *l, const char *text)
{
    while (*text != 0)
    {
        put_char(l, *text++);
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

    while (n > 0)
    {
        put_char(l, digits[--n]);
    }
}

static void put_signed(line *l, s32 number)
{
    if (number < 0)
    {
        put_char(l, '-');
    }

    put_number(l, number < 0 ? 0u - (u32)number : (u32)number);
}

// A piece of the script in a message, at most <most> bytes of it and "..." for the rest, never half a UTF-8 character;
// a control character (a NUL of a UTF-16 file, say) as '?', so that the message goes on after it.
static void put_shown(line *l, const char *text, unsigned int count, unsigned int most)
{
    unsigned int shown = count;
    if (count > most)
    {
        shown = most;
        while (shown > 0 && ((u8)text[shown] & 0xC0u) == 0x80u)
        {
            shown--;
        }
    }

    for (unsigned int i = 0; i < shown; i++)
    {
        put_char(l, (u8)text[i] < 0x20u || text[i] == 0x7F ? '?' : text[i]);
    }

    if (shown < count)
    {
        put(l, "...");
    }
}

// A path as UTF-8 (a lone surrogate as U+FFFD), at most SHOWN_BYTES of it.
static void put_path(line *l, const WCHAR *text)
{
    char utf8[SHOWN_BYTES + 4];
    unsigned int n = 0;
    for (unsigned int i = 0; text[i] != 0 && n <= SHOWN_BYTES; i++)
    {
        unsigned int c = (unsigned int)text[i];
        unsigned int next = (unsigned int)text[i + 1];
        if (c >= 0xD800u && c < 0xDC00u && next >= 0xDC00u && next < 0xE000u)
        {
            c = 0x10000u + ((c - 0xD800u) << 10) + (next - 0xDC00u);
            i++;
        }
        else if (c >= 0xD800u && c < 0xE000u)
        {
            c = 0xFFFDu;
        }

        // n is at most SHOWN_BYTES here, so its 4 bytes at most fit
        if (c < 0x80u)
        {
            utf8[n++] = (char)c;
        }
        else if (c < 0x800u)
        {
            utf8[n++] = (char)(0xC0u | (c >> 6));
            utf8[n++] = (char)(0x80u | (c & 0x3Fu));
        }
        else if (c < 0x10000u)
        {
            utf8[n++] = (char)(0xE0u | (c >> 12));
            utf8[n++] = (char)(0x80u | ((c >> 6) & 0x3Fu));
            utf8[n++] = (char)(0x80u | (c & 0x3Fu));
        }
        else
        {
            utf8[n++] = (char)(0xF0u | (c >> 18));
            utf8[n++] = (char)(0x80u | ((c >> 12) & 0x3Fu));
            utf8[n++] = (char)(0x80u | ((c >> 6) & 0x3Fu));
            utf8[n++] = (char)(0x80u | (c & 0x3Fu));
        }
    }

    put_shown(l, utf8, n, SHOWN_BYTES);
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
    put_char(&traced, ' ');
    return 1;
}

static void trace_end(void)
{
    put_char(&traced, '\n');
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

// ---- The script ------------------------------------------------------------------------------------------------------

static int is_space(char c)
{
    return c == ' ' || c == '\t';
}

static int hex_digit(char c)
{
    return c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
}

// The next word of text from <at> on: where it starts, and <at> after it; how long it is, 0 at the end.
static unsigned int next_word(const char *text, unsigned int count, unsigned int *at, const char **word)
{
    while (*at < count && is_space(text[*at]))
    {
        ++*at;
    }

    unsigned int start = *at;
    while (*at < count && !is_space(text[*at]))
    {
        ++*at;
    }

    *word = text + start;
    return *at - start;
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

static const char *const step_names[STEPS] = { "keep", "up", "down", "open", "close", "accept", "set", "read", "remove", "end" };
static const char *const state_names[] = { "off", "searching", "connected" };
static const char *const attribute_names[ATTRIBUTES] = { "onoff", "level", "temperature" };

// The number the word is, whole and in decimal; -1 for any other word, or one over 65535.
static s32 parse_number(const char *word, unsigned int count)
{
    s32 number = 0;
    for (unsigned int i = 0; i < count; i++)
    {
        if (word[i] < '0' || word[i] > '9' || number > 65535)
        {
            return -1;
        }

        number = number * 10 + (word[i] - '0');
    }

    return count == 0 || number > 65535 ? -1 : number;
}

// accept's code: an install code's hex digits, with no spaces in it, the checksum right as Zigbee.JoinWithCode wants it.
static int parse_code(const char *word, unsigned int count, step *s)
{
    if (count > CODE_BYTES * 2 || (count & 1u) != 0)
    {
        return 0;
    }

    for (unsigned int i = 0; i < count; i++)
    {
        int digit = hex_digit(word[i]);
        if (digit < 0)
        {
            return 0;
        }

        s->code[i >> 1] = (u8)((i & 1u) == 0 ? digit << 4 : s->code[i >> 1] | digit);
    }

    s->code_count = (s32)(count >> 1);
    return chipsharp_zigbee_is_code(s->code, s->code_count);
}

// Reads the step and returns 1; or puts the reason the line is not one, e.g. "there is no step ...", and returns 0.
static int parse_step(const char *text, unsigned int count, step *s, line *why)
{
    unsigned int at = 0;
    const char *word;
    unsigned int length = next_word(text, count, &at, &word);

    // the time: a whole number of milliseconds, from 0
    unsigned long long time = 0;
    for (unsigned int i = 0; i < length; i++)
    {
        if (word[i] < '0' || word[i] > '9')
        {
            put(why, "it does not start with a time, a whole number of milliseconds from 0");
            return 0;
        }

        if (i < 18)
        {
            time = time * 10u + (unsigned int)(word[i] - '0');
        }
    }

    if (length > 18)
    {
        put(why, "its time is not a whole number of milliseconds from 0");
        return 0;
    }

    length = next_word(text, count, &at, &word);
    if (length == 0)
    {
        put(why, "it has a time and no step");
        return 0;
    }

    int kind = 0;
    while (kind < STEPS && !same_word(word, length, step_names[kind]))
    {
        kind++;
    }

    if (kind == STEPS)
    {
        put(why, "there is no step \"");
        put_shown(why, word, length, 40);
        put(why, "\" (the steps are keep, up, down, open, close, accept, set, read, remove and end)");
        return 0;
    }

    s->time = time;
    s->kind = (step_kind)kind;
    if (s->kind == STEP_KEEP && time != 0)
    {
        put(why, "keep says what the board kept before this run, so its time is 0");
        return 0;
    }

    int more = s->kind == STEP_ACCEPT || s->kind == STEP_SET || s->kind == STEP_READ;
    if (s->kind == STEP_ACCEPT)
    {
        length = next_word(text, count, &at, &word);
        if (!parse_code(word, length, s))
        {
            put(why, "accept takes an install code: 16, 20, 28 or 36 hex digits in one word, the last four the right checksum");
            return 0;
        }
    }
    else if (more)
    {
        length = next_word(text, count, &at, &word);
        s->device = parse_number(word, length);
        length = next_word(text, count, &at, &word);
        s->attribute = 0;
        while (s->attribute < ATTRIBUTES && !same_word(word, length, attribute_names[s->attribute]))
        {
            s->attribute++;
        }

        if (s->kind == STEP_READ)
        {
            if (s->device < 1 || s->device > LAST_DEVICE || s->attribute == ATTRIBUTES)
            {
                put(why, "read takes a device's number, 1 to 8, and onoff, level or temperature");
                return 0;
            }
        }
        else
        {
            length = next_word(text, count, &at, &word);
            s->value = parse_number(word, length);
            if (s->device < 1 || s->device > LAST_DEVICE || s->value < 0
                || !((s->attribute == ATTRIBUTE_ON_OFF && s->value <= 1)
                    || (s->attribute == ATTRIBUTE_LEVEL && s->value <= LEVEL_MAXIMUM)))
            {
                put(why, "set takes a device's number, 1 to 8, and onoff with 0 or 1, or level with 0 to 254");
                return 0;
            }
        }
    }

    if (next_word(text, count, &at, &word) != 0)
    {
        put(why, step_names[kind]);
        put(why, more ? " takes nothing after that" : " takes nothing after it");
        return 0;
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

// The next line that is a step: not empty, not all spaces, not a comment (#); 0 at the script's end.
static int next_step(const char **text, unsigned int *count)
{
    while (next_line(text, count))
    {
        unsigned int i = 0;
        while (i < *count && is_space((*text)[i]))
        {
            i++;
        }

        if (i < *count && (*text)[i] != '#')
        {
            return 1;
        }
    }

    return 0;
}

// The script from its start again, after a UTF-8 byte order mark.
static void rewind_script(void)
{
    script_at = script_count >= 3 && (u8)script[0] == 0xEF && (u8)script[1] == 0xBB && (u8)script[2] == 0xBF ? 3 : 0;
    script_line = 0;
}

__declspec(noreturn) static void bad_line(const char *text, unsigned int count, line *why)
{
    line l;
    l.count = 0;
    put(&l, "System.FormatException: Line ");
    put_number(&l, script_line);
    put(&l, " of the Zigbee network's script (CHIPSHARP_ZIGBEE_SCRIPT), \"");
    put_shown(&l, text, count, SHOWN_BYTES);
    put(&l, "\", is not a step: ");
    why->text[why->count] = 0;
    put(&l, why->text);
    put_char(&l, '.');
    stop(&l);
}

// Every line checked: the first that is not a step stops the program.
static void check_script(void)
{
    unsigned long long before = 0;
    const char *text;
    unsigned int count;
    rewind_script();
    while (next_step(&text, &count))
    {
        line why;
        why.count = 0;
        if (!parse_step(text, count, &pending, &why))
        {
            bad_line(text, count, &why);
        }

        if (pending.time < before)
        {
            put(&why, "its time is before the step above's: the steps go in order");
            bad_line(text, count, &why);
        }

        before = pending.time;
    }

    rewind_script();
}

// The value of an environment variable into value; 0 when it is not set (or empty, or longer than a path).
static int variable(const WCHAR *name, WCHAR *value)
{
    DWORD units = GetEnvironmentVariableW(name, value, PATH_UNITS);
    return units > 0 && units < PATH_UNITS;
}

__declspec(noreturn) static void file_failure(const char *what, const WCHAR *name, const char *after)
{
    line l;
    l.count = 0;
    put(&l, "System.IO.IOException: ");
    put(&l, what);
    put(&l, ", '");
    put_path(&l, name);
    put(&l, "', ");
    put(&l, after);
    stop(&l);
}

#define SCRIPT_FILE "The Zigbee network's script (CHIPSHARP_ZIGBEE_SCRIPT)"
#define TRACE_FILE "The Zigbee trace (CHIPSHARP_ZIGBEE_TRACE)"

// The script, whole, into script; the file, still open.
static HANDLE read_script(void)
{
    // no other program may write it meanwhile, nor this one: a trace of the same name is refused (chipsharp_zigbee_port_begin)
    HANDLE file = CreateFileW(script_path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, 0, OPEN_EXISTING,
                              FILE_ATTRIBUTE_NORMAL, 0);
    if (file == INVALID_HANDLE_VALUE)
    {
        file_failure(SCRIPT_FILE, script_path, "cannot be read.");
    }

    for (;;)
    {
        DWORD got = 0;
        char more = 0;
        int full = script_count == SCRIPT_BYTES;
        if (!ReadFile(file, full ? &more : script + script_count, full ? 1u : SCRIPT_BYTES - script_count, &got, 0))
        {
            file_failure(SCRIPT_FILE, script_path, "cannot be read.");
        }

        if (got == 0)
        {
            return file;
        }

        if (full)
        {
            file_failure(SCRIPT_FILE, script_path, "has more than a megabyte (1048576 bytes).");
        }

        script_count += got;
    }
}

static int same_path(const WCHAR *a, const WCHAR *b)
{
    unsigned int i = 0;
    while (a[i] != 0 && a[i] == b[i])
    {
        i++;
    }

    return a[i] == b[i];
}

// ---- The network -----------------------------------------------------------------------------------------------------

static void become(s32 next)
{
    if (next != state)
    {
        state = next;
        if (trace_start())
        {
            put(&traced, "state ");
            put(&traced, state_names[next]);
            trace_end();
        }

        chipsharp_zigbee_changed(next);
    }
}

// "<what> <device> <attribute>": the start of a line about a device's value.
static void put_value_of(line *l, const char *what, s32 device, s32 attribute)
{
    put(l, what);
    put_char(l, ' ');
    put_number(l, (unsigned long long)device);
    put_char(l, ' ');
    put(l, attribute_names[attribute]);
}

// The network changes a value, or reads one.
static void take_value(const step *s)
{
    int here = state == STATE_CONNECTED && in_reach;
    int has = here && chipsharp_zigbee_has(s->device, s->attribute);
    if (trace_start())
    {
        put_value_of(&traced, s->kind == STEP_SET ? "network set" : "network read", s->device, s->attribute);
        if (s->kind == STEP_SET)
        {
            put_char(&traced, ' ');
            put_signed(&traced, s->value);
        }

        if (!has)
        {
            put(&traced, here ? " refused (the device has no such value)" : " dropped (not connected)");
        }
        else if (s->kind == STEP_READ)
        {
            s32 value = chipsharp_zigbee_value(s->device, s->attribute);
            put(&traced, value == VALUE_UNKNOWN ? " is unknown" : " is ");
            if (value != VALUE_UNKNOWN)
            {
                put_signed(&traced, value);
            }
        }

        trace_end();
    }

    if (has && s->kind == STEP_SET)
    {
        chipsharp_zigbee_set(s->device, s->attribute, s->value);
    }
}

static void take(const step *s)
{
    if (s->kind == STEP_SET || s->kind == STEP_READ)
    {
        take_value(s);
        return;
    }

    if (s->kind == STEP_END)
    {
        trace_text("end");
        ExitProcess(0);
    }

    if (trace_start())
    {
        put(&traced, "network ");
        put(&traced, step_names[s->kind]);
        if (s->kind == STEP_ACCEPT)
        {
            put(&traced, " a code of ");
            put_number(&traced, (unsigned long long)s->code_count * 2u);
            put(&traced, " digits");
        }
        else if (s->kind == STEP_REMOVE && (state != STATE_CONNECTED || !in_reach))
        {
            put(&traced, " dropped (not connected)");
        }

        trace_end();
    }

    switch (s->kind)
    {
        case STEP_KEEP:
            kept = 1;
            break;

        case STEP_UP:
            in_reach = 1;
            break;

        case STEP_DOWN:
            in_reach = 0;
            if (state == STATE_CONNECTED && role != ROLE_ROUTER)
            {
                become(STATE_SEARCHING);
            }

            break;

        case STEP_OPEN:
        case STEP_CLOSE:
            is_open = s->kind == STEP_OPEN;
            break;

        case STEP_ACCEPT:
            for (s32 i = 0; i < s->code_count; i++)
            {
                accepted_code[i] = s->code[i];
            }

            accepted_count = s->code_count;
            break;

        default: // remove
            if (state == STATE_CONNECTED && in_reach)
            {
                kept = 0;
                looking = 0;
                become(STATE_OFF);
            }

            break;
    }
}

// The network takes the steps whose time has come.
static void take_steps(void)
{
    for (;;)
    {
        if (!has_pending)
        {
            const char *text;
            unsigned int count;
            line why;
            why.count = 0;
            if (!next_step(&text, &count) || !parse_step(text, count, &pending, &why)) // checked when it was read
            {
                return;
            }

            has_pending = 1;
        }

        if (pending.time > now)
        {
            return;
        }

        has_pending = 0;
        take(&pending);
    }
}

// The board has the network's key, and keeps the network.
static void let_in(void)
{
    kept = 1;
    asked_count = 0;
    become(STATE_CONNECTED);
}

// ---- The port (see chipsharp_zigbee.c) ---------------------------------------------------------------------------------

void chipsharp_zigbee_port_begin(void)
{
    HANDLE script_file = 0;
    if (variable(L"CHIPSHARP_ZIGBEE_SCRIPT", script_path))
    {
        script_file = read_script();
        check_script();
    }

    // made while the script is open and shared for reading only, so that Windows refuses a trace that is the script, under
    // whatever name, before it empties it; Linux has no such sharing, so the same path is refused here
    if (variable(L"CHIPSHARP_ZIGBEE_TRACE", path))
    {
        if (script_file == 0 || !same_path(path, script_path))
        {
            trace = CreateFileW(path, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_DELETE, 0, CREATE_ALWAYS,
                                FILE_ATTRIBUTE_NORMAL, 0);
        }

        if (trace == 0 || trace == INVALID_HANDLE_VALUE)
        {
            trace = 0;
            file_failure(TRACE_FILE, path, "cannot be written (its folder must be there, and it cannot be the script).");
        }
    }

    if (script_file != 0)
    {
        CloseHandle(script_file);
    }

    take_steps(); // those at 0
}

void chipsharp_zigbee_port_poll(void)
{
    now++;
    take_steps();
    if (!looking || state != STATE_SEARCHING)
    {
        return;
    }

    if (kept)
    {
        // a router is in the network it keeps by itself; an end device needs somebody of it
        if (in_reach || role == ROLE_ROUTER)
        {
            become(STATE_CONNECTED);
        }
    }
    else if (in_reach && asked_count == 0)
    {
        if (is_open)
        {
            let_in();
        }
    }
    else if (in_reach && (is_open || accepted_count > 0))
    {
        // an open network lets the board try too, and gives it a key it cannot read without knowing its code
        int same = asked_count == accepted_count;
        for (s32 i = 0; same && i < asked_count; i++)
        {
            same = asked_code[i] == accepted_code[i];
        }

        trace_text(same ? "network took the code" : "network refused the code");
        if (same)
        {
            let_in();
        }
        else
        {
            looking = 0;
            chipsharp_zigbee_refused();
        }
    }
}

void chipsharp_zigbee_port_wait(void)
{
    chipsharp_zigbee_port_poll();
}

u32 chipsharp_zigbee_port_now(void)
{
    return (u32)now;
}

s32 chipsharp_zigbee_port_has_network(void)
{
    return kept;
}

s32 chipsharp_zigbee_port_start(s32 wanted, const u8 *code, s32 count)
{
    static const char *const kinds[] = { "on/off light", "dimmable light", "outlet", "temperature sensor" };
    static const char *const joins[] = { "join as a sleepy end device", "join as an end device", "join as a router" };
    for (s32 device = 1; !listed && device <= chipsharp_zigbee_device_count(); device++)
    {
        if (trace_start())
        {
            put(&traced, "device ");
            put_number(&traced, (unsigned long long)device);
            put_char(&traced, ' ');
            put(&traced, kinds[chipsharp_zigbee_kind(device)]);
            trace_end();
        }
    }

    listed = 1;
    if (trace_start())
    {
        put(&traced, joins[wanted]);
        if (count > 0)
        {
            put(&traced, " with a code of ");
            put_number(&traced, (unsigned long long)count * 2u);
            put(&traced, " digits");
        }

        trace_end();
    }

    for (s32 i = 0; i < count; i++)
    {
        asked_code[i] = code[i];
    }

    asked_count = count;
    role = wanted;
    looking = 1;
    become(STATE_SEARCHING);
    return 1;
}

void chipsharp_zigbee_port_stop(void)
{
    if (state != STATE_OFF)
    {
        trace_text("leave");
    }

    looking = 0;
    asked_count = 0;
    become(STATE_OFF);
}

void chipsharp_zigbee_port_forget(void)
{
    trace_text("forget");
    kept = 0;
}

s32 chipsharp_zigbee_port_report(s32 device, s32 attribute, s32 value, s32 send)
{
    if (trace_start())
    {
        put_value_of(&traced, "report", device, attribute);
        put_char(&traced, ' ');
        put_signed(&traced, value);
        put(&traced, send ? "" : " kept (not connected)");
        trace_end();
    }

    return 1;
}

void chipsharp_zigbee_port_random(u8 *data, s32 count)
{
    static const char text[] = "ChipSharp's code"; // 16 characters: the same code in every run
    for (s32 i = 0; i < count; i++)
    {
        data[i] = (u8)text[i & 15];
    }
}

void chipsharp_zigbee_port_address(u8 *data)
{
    for (int i = 0; i < 8; i++)
    {
        data[i] = own_address[i];
    }
}

void chipsharp_zigbee_port_lock(void)
{
    // one thread: the network's steps run inside the program's own calls
}

void chipsharp_zigbee_port_unlock(void)
{
}
