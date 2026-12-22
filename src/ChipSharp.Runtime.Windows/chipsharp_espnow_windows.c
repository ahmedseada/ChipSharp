// ChipSharp runtime for Windows x64 programs: the ESP-NOW of the PC's stand-in (ChipSharp.Hardware's EspNow, the target's
// "espNow" capability). A PC has no radio that speaks it: the other ESP32s are peers that a script plays, and a trace
// says what the program sent and what they did, as the Bluetooth LE stand-in's phone and trace do
// (chipsharp_ble_windows.c; docs/hardware/esp-now.md, "On the PC"). Nothing is on the air.
//
// Freestanding: no headers and no C runtime; the target's "link.imports" lists the kernel32 functions. No heap: the
// script, the queue and the line being written are static.
//
// Two environment variables, read at the program's first call of a member of EspNow:
//   CHIPSHARP_ESPNOW_SCRIPT  the peers' script, a text file (at most SCRIPT_BYTES), read whole and checked then: a line
//                            that is not a step stops the program (FormatException). Not set: no peer, so no message
//                            comes and only a broadcast is sent
//   CHIPSHARP_ESPNOW_TRACE   the trace, a text file made anew (or emptied), each line written as it happens; opened
//                            after the script was read and found good, and never the script itself. Not set: no trace,
//                            and no file anywhere
//
// The clock is the stand-in's own, in milliseconds, 0 at the start. Each call of EspNow.Receive, Available and Send
// moves it 1 ms on and lets the peers take the steps whose time has come, then does its work; a Send that is not
// acknowledged then waits its timeout out, which moves the clock that much on, the steps of that time taken as it
// passes. Nothing else moves it (not the PC's clock, not Timing's delays), and no real time passes: the same program
// with the same script gives the same trace however busy the PC is.
//
// The script: "<ms> <step> [arguments]" a line, the words split by spaces (or tabs); LF or CR LF; an empty line, or one
// that starts with #, is skipped; a UTF-8 byte order mark is skipped. The times go up, from 1. The steps:
//   acknowledge <mac>       that peer's radio acknowledges what the program sends it from then on
//   ignore <mac>            it does not any more (switched off, out of reach, on another channel), as every peer the
//                           script has not named
//   message <mac> <bytes>   a message of 1 to 250 bytes comes from it
//   end                     the program ends there, exit code 0
// A MAC address is written as MacAddress.TryParse reads one, a byte as two hex digits, any case.
//
// The trace: "<ms> <event>" a line, UTF-8, LF; an address as MacAddress prints it, a byte as two upper-case hex digits.
// What the program does: start channel <n> (0: the station's), stop, send <mac> <bytes>, and then " not acknowledged" or
// " refused (20 peers)" when it was; what the peers do: "peer " and the step, a message with " dropped (queue full)" or
// " dropped (not started)" when it was; end.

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

// ESP-IDF v6.1.1's components/esp_wifi/include/esp_now.h: the most bytes a message has (ESP_NOW_MAX_DATA_LEN, ESP-NOW
// version 1.0) and the most addresses a chip sends to, the broadcast address among them (ESP_NOW_MAX_TOTAL_PEER_NUM).
#define MESSAGE_BYTES 250
#define SENT_PEERS 20
// The messages that wait for EspNow.Receive (chipsharp_hardware.h, "ESP-NOW").
#define QUEUE_MESSAGES 8
// The peers of the script that acknowledge at one time: more than a program can send to.
#define SCRIPT_PEERS 64
// The longest script: a megabyte, in .bss, which Windows gives a page at a time when it is used.
#define SCRIPT_BYTES (1u << 20)
// A line of the trace, or a message: the longest is a send of MESSAGE_BYTES bytes, under 850 bytes.
#define LINE_BYTES 2048u
// The longest path an environment variable holds, in UTF-16 code units with its 0.
#define PATH_UNITS 32768u
// How much of a path or a script's line a message shows (chipsharp_fail prints 900 bytes).
#define SHOWN_BYTES 300u

// The stand-in's own address, EspNow.Address: 02:00:00:00:00:01, a locally administered one (its first byte has the X bit,
// 0x02: RFC 9542, 2.1.1), so no maker's.
#define OWN_HIGH 0x0200
#define OWN_LOW 0x00000001u

// A MAC address as the contract hands it over: its first two bytes, the first in bits 8 to 15, and its last four, the
// third in the highest 8 bits.
typedef struct
{
    u32 high;
    u32 low;
} mac;

typedef enum
{
    STEP_ACKNOWLEDGE,
    STEP_IGNORE,
    STEP_MESSAGE,
    STEP_END,
} step_kind;

typedef struct
{
    unsigned long long time;
    step_kind kind;
    mac peer;
    u8 bytes[MESSAGE_BYTES];
    s32 count;
} step;

typedef struct
{
    mac from;
    u8 bytes[MESSAGE_BYTES];
    s32 count;
} message;

// A set of addresses, in no order.
typedef struct
{
    mac *peers;
    s32 room;
    s32 count;
} peer_set;

static unsigned long long now;       // the stand-in's clock, ms
static HANDLE trace = 0;             // the trace file, or 0 for none
static int begun;                    // the script was read and the trace opened
static int started;                  // from EspNow.Start until EspNow.Stop

static char script[SCRIPT_BYTES];
static unsigned int script_count;    // bytes of it; 0 with no script
static unsigned int script_at;       // the start of the next line to read
static unsigned int script_line;     // that line's number, from 1
static step pending;                 // the next step, read but not taken
static int has_pending;

static message queue[QUEUE_MESSAGES];
static s32 queue_first;
static s32 queue_count;
static mac sender;                   // the last message's that EspNow.Receive gave

static mac acknowledging_peers[SCRIPT_PEERS];
static peer_set acknowledging = { acknowledging_peers, SCRIPT_PEERS, 0 };
static mac sent_peers[SENT_PEERS];   // the addresses the program sent to since EspNow.Start
static peer_set sent = { sent_peers, SENT_PEERS, 0 };

static WCHAR path[PATH_UNITS];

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

// " XX XX ...": each byte after a space, in upper case, as in the Bluetooth LE stand-in's trace.
static void put_hex_bytes(line *l, const u8 *bytes, s32 count)
{
    static const char digits[] = "0123456789ABCDEF";
    for (s32 i = 0; i < count; i++)
    {
        put_char(l, ' ');
        put_char(l, digits[bytes[i] >> 4]);
        put_char(l, digits[bytes[i] & 15u]);
    }
}

// " 24:0a:c4:12:34:56": an address after a space, as MacAddress prints it.
static void put_mac(line *l, mac address)
{
    static const char digits[] = "0123456789abcdef";
    for (int i = 0; i < 6; i++)
    {
        u32 byte = (i < 2 ? address.high >> (8 - i * 8) : address.low >> (40 - i * 8)) & 255u;
        put_char(l, i == 0 ? ' ' : ':');
        put_char(l, digits[byte >> 4]);
        put_char(l, digits[byte & 15u]);
    }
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

// "<what> 24:0a:c4:12:34:56 XX XX ...<why>", e.g. "send 24:0a:c4:12:34:56 01 not acknowledged".
static void trace_message(const char *what, mac address, const u8 *bytes, s32 count, const char *why)
{
    if (trace_start())
    {
        put(&traced, what);
        put_mac(&traced, address);
        put_hex_bytes(&traced, bytes, count);
        put(&traced, why);
        trace_end();
    }
}

// ---- Addresses -------------------------------------------------------------------------------------------------------

static int same_mac(mac a, mac b)
{
    return a.high == b.high && a.low == b.low;
}

// Where the address is in the set; -1 when it is not.
static s32 find(const peer_set *set, mac address)
{
    for (s32 i = 0; i < set->count; i++)
    {
        if (same_mac(set->peers[i], address))
        {
            return i;
        }
    }

    return -1;
}

// The address in the set from now on; 0 when the set is full and does not have it.
static int add(peer_set *set, mac address)
{
    if (find(set, address) >= 0)
    {
        return 1;
    }

    if (set->count >= set->room)
    {
        return 0;
    }

    set->peers[set->count++] = address;
    return 1;
}

static void take_away(peer_set *set, mac address)
{
    s32 at = find(set, address);
    if (at >= 0)
    {
        set->peers[at] = set->peers[--set->count];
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

// The byte written as the two hex digits at text; -1 for any other text.
static int hex_byte(const char *text)
{
    int high = hex_digit(text[0]);
    int low = high < 0 ? -1 : hex_digit(text[1]);
    return low < 0 ? -1 : high << 4 | low;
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

// A MAC address as MacAddress.TryParse reads one: six pairs of hex digits, all between ':' or all between '-'.
static int parse_mac(const char *word, unsigned int count, mac *address)
{
    if (count != 17 || (word[2] != ':' && word[2] != '-'))
    {
        return 0;
    }

    u32 bytes[6];
    for (int i = 0; i < 6; i++)
    {
        int byte = hex_byte(word + i * 3);
        if (byte < 0 || (i < 5 && word[i * 3 + 2] != word[2]))
        {
            return 0;
        }

        bytes[i] = (u32)byte;
    }

    address->high = bytes[0] << 8 | bytes[1];
    address->low = bytes[2] << 24 | bytes[3] << 16 | bytes[4] << 8 | bytes[5];
    return 1;
}

static const char *const step_names[] = { "acknowledge", "ignore", "message", "end" };

// Reads the step and returns 1; or puts the reason the line is not one, e.g. "there is no step ...", and returns 0.
static int parse_step(const char *text, unsigned int count, step *s, line *why)
{
    unsigned int at = 0;
    const char *word;
    unsigned int length = next_word(text, count, &at, &word);

    // the time: a whole number of milliseconds, from 1
    unsigned long long time = 0;
    for (unsigned int i = 0; i < length; i++)
    {
        if (word[i] < '0' || word[i] > '9')
        {
            put(why, "it does not start with a time, a whole number of milliseconds from 1");
            return 0;
        }

        if (i < 18)
        {
            time = time * 10u + (unsigned int)(word[i] - '0');
        }
    }

    if (time == 0 || length > 18)
    {
        put(why, "its time is not a whole number of milliseconds from 1");
        return 0;
    }

    length = next_word(text, count, &at, &word);
    if (length == 0)
    {
        put(why, "it has a time and no step");
        return 0;
    }

    int kind = 0;
    while (kind < 4 && !same_word(word, length, step_names[kind]))
    {
        kind++;
    }

    if (kind == 4)
    {
        put(why, "there is no step \"");
        put_shown(why, word, length, 40);
        put(why, "\" (the steps are acknowledge, ignore, message and end)");
        return 0;
    }

    s->time = time;
    s->kind = (step_kind)kind;
    s->count = 0;
    if (s->kind != STEP_END)
    {
        length = next_word(text, count, &at, &word);
        if (!parse_mac(word, length, &s->peer))
        {
            put(why, step_names[kind]);
            put(why, " takes a MAC address, e.g. 24:0a:c4:12:34:56");
            return 0;
        }

        // the first byte's lowest bit, M: a group's address, the broadcast one among them (RFC 9542, 2.1.1)
        if ((s->peer.high & 0x0100u) != 0)
        {
            put(why, "a peer's address is a single device's, not a group's or the broadcast address");
            return 0;
        }
    }

    // a message's bytes: two hex digits each
    while ((length = next_word(text, count, &at, &word)) != 0)
    {
        if (s->kind != STEP_MESSAGE)
        {
            put(why, step_names[kind]);
            put(why, s->kind == STEP_END ? " takes nothing after it" : " takes nothing after its MAC address");
            return 0;
        }

        int byte = length == 2 ? hex_byte(word) : -1;
        if (byte < 0)
        {
            put_char(why, '"');
            put_shown(why, word, length, 40);
            put(why, "\" is not a byte: a byte is two hex digits");
            return 0;
        }

        if (s->count == MESSAGE_BYTES)
        {
            put(why, "a message has at most 250 bytes");
            return 0;
        }

        s->bytes[s->count++] = (u8)byte;
    }

    if (s->kind == STEP_MESSAGE && s->count == 0)
    {
        put(why, "a message has 1 to 250 bytes, and this one has none");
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
    put(&l, " of the ESP-NOW peers' script (CHIPSHARP_ESPNOW_SCRIPT), \"");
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
        step s;
        if (!parse_step(text, count, &s, &why))
        {
            bad_line(text, count, &why);
        }

        if (s.time < before)
        {
            put(&why, "its time is before the step above's: the steps go in order");
            bad_line(text, count, &why);
        }

        before = s.time;
        if (s.kind == STEP_IGNORE)
        {
            take_away(&acknowledging, s.peer);
        }
        else if (s.kind == STEP_ACKNOWLEDGE && !add(&acknowledging, s.peer))
        {
            put(&why, "at most 64 peers acknowledge at a time");
            bad_line(text, count, &why);
        }
    }

    acknowledging.count = 0;
    rewind_script();
}

// The value of an environment variable into path; 0 when it is not set (or empty, or longer than a path).
static int variable(const WCHAR *name)
{
    DWORD units = GetEnvironmentVariableW(name, path, PATH_UNITS);
    return units > 0 && units < PATH_UNITS;
}

__declspec(noreturn) static void file_failure(const char *what, const char *after)
{
    line l;
    l.count = 0;
    put(&l, "System.IO.IOException: ");
    put(&l, what);
    put(&l, ", '");
    put_path(&l, path);
    put(&l, "', ");
    put(&l, after);
    stop(&l);
}

#define SCRIPT_FILE "The ESP-NOW peers' script (CHIPSHARP_ESPNOW_SCRIPT)"

// The script, whole, into script; the file, still open.
static HANDLE read_script(void)
{
    // no other program may write it meanwhile, nor this one: a trace of the same name is refused (begin)
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, 0, OPEN_EXISTING,
                              FILE_ATTRIBUTE_NORMAL, 0);
    if (file == INVALID_HANDLE_VALUE)
    {
        file_failure(SCRIPT_FILE, "cannot be read.");
    }

    for (;;)
    {
        DWORD got = 0;
        char more = 0;
        int full = script_count == SCRIPT_BYTES;
        if (!ReadFile(file, full ? &more : script + script_count, full ? 1u : SCRIPT_BYTES - script_count, &got, 0))
        {
            file_failure(SCRIPT_FILE, "cannot be read.");
        }

        if (got == 0)
        {
            return file;
        }

        if (full)
        {
            file_failure(SCRIPT_FILE, "has more than a megabyte (1048576 bytes).");
        }

        script_count += got;
    }
}

// At the program's first call of a member: the script read and checked, then the trace made.
static void begin(void)
{
    if (begun)
    {
        return;
    }

    begun = 1;
    HANDLE script_file = 0;
    if (variable(L"CHIPSHARP_ESPNOW_SCRIPT"))
    {
        script_file = read_script();
        check_script();
    }

    // made while the script is open and shared for reading only, so that Windows refuses a trace that is the script,
    // under whatever name, before it empties it
    if (variable(L"CHIPSHARP_ESPNOW_TRACE"))
    {
        trace = CreateFileW(path, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_DELETE, 0, CREATE_ALWAYS,
                            FILE_ATTRIBUTE_NORMAL, 0);
        if (trace == INVALID_HANDLE_VALUE)
        {
            trace = 0;
            file_failure("The ESP-NOW trace (CHIPSHARP_ESPNOW_TRACE)",
                         "cannot be written (its folder must be there, and it cannot be the script).");
        }
    }

    if (script_file != 0)
    {
        CloseHandle(script_file);
    }
}

// ---- The peers -------------------------------------------------------------------------------------------------------

static void take(const step *s)
{
    if (s->kind == STEP_END)
    {
        if (trace_start())
        {
            put(&traced, "end");
            trace_end();
        }

        ExitProcess(0);
    }

    if (s->kind != STEP_MESSAGE)
    {
        trace_message(s->kind == STEP_ACKNOWLEDGE ? "peer acknowledge" : "peer ignore", s->peer, 0, 0, "");
        if (s->kind == STEP_ACKNOWLEDGE)
        {
            add(&acknowledging, s->peer); // there is room: check_script counted them
        }
        else
        {
            take_away(&acknowledging, s->peer);
        }

        return;
    }

    int full = queue_count == QUEUE_MESSAGES;
    trace_message("peer message", s->peer, s->bytes, s->count,
                  !started ? " dropped (not started)" : full ? " dropped (queue full)" : "");
    if (started && !full)
    {
        message *m = &queue[(queue_first + queue_count++) % QUEUE_MESSAGES];
        m->from = s->peer;
        m->count = s->count;
        for (s32 i = 0; i < s->count; i++)
        {
            m->bytes[i] = s->bytes[i];
        }
    }
}

// Moves the clock on by <milliseconds>, the peers taking each step at its time.
static void pass(s32 milliseconds)
{
    unsigned long long until = now + (unsigned long long)milliseconds;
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
                break;
            }

            has_pending = 1;
        }

        if (pending.time > until)
        {
            break;
        }

        now = pending.time;
        has_pending = 0;
        take(&pending);
    }

    now = until;
}

// ---- EspNow (src/ChipSharp.Runtime.Shared/chipsharp_hardware.h, "ESP-NOW") ----------------------------------------------

s32 ChipSharp_Runtime_EspNowStart(s32 channel)
{
    begin();
    started = 1; // again: another channel, the messages waiting and the addresses sent to stay
    if (trace_start())
    {
        put(&traced, "start channel ");
        put_number(&traced, (unsigned long long)channel);
        trace_end();
    }

    return 1;
}

void ChipSharp_Runtime_EspNowStop(void)
{
    begin();
    if (!started)
    {
        return;
    }

    started = 0;
    queue_count = 0;
    sent.count = 0; // ESP-IDF's esp_now_deinit forgets every peer (its guide's "Initialization and Deinitialization")
    if (trace_start())
    {
        put(&traced, "stop");
        trace_end();
    }
}

s32 ChipSharp_Runtime_EspNowSend(s32 peer_high, u32 peer_low, const u8 *data, s32 count, s32 timeout)
{
    begin();
    if (!started)
    {
        chipsharp_fail("System.InvalidOperationException: EspNow.Send needs ESP-NOW started: call EspNow.Start first.");
    }

    pass(1);
    mac peer = { (u32)peer_high & 0xFFFFu, peer_low };
    if (!add(&sent, peer))
    {
        trace_message("send", peer, data, count, " refused (20 peers)");
        return 0;
    }

    int everyone = peer.high == 0xFFFFu && peer.low == 0xFFFFFFFFu; // a broadcast, which nobody acknowledges
    int reached = everyone || find(&acknowledging, peer) >= 0;
    trace_message("send", peer, data, count, reached ? "" : " not acknowledged");
    if (!reached)
    {
        pass(timeout);
    }

    return reached;
}

s32 ChipSharp_Runtime_EspNowReceive(u8 *data, s32 count)
{
    begin();
    pass(1);
    if (queue_count == 0)
    {
        return 0;
    }

    const message *m = &queue[queue_first];
    queue_first = (queue_first + 1) % QUEUE_MESSAGES;
    queue_count--;
    sender = m->from;
    s32 given = m->count < count ? m->count : count;
    for (s32 i = 0; i < given; i++)
    {
        data[i] = m->bytes[i];
    }

    return given;
}

s32 ChipSharp_Runtime_EspNowSenderHigh(void)
{
    return (s32)sender.high;
}

u32 ChipSharp_Runtime_EspNowSenderLow(void)
{
    return sender.low;
}

s32 ChipSharp_Runtime_EspNowAvailable(void)
{
    begin();
    pass(1);
    return queue_count;
}

s32 ChipSharp_Runtime_EspNowAddressHigh(void)
{
    begin();
    return OWN_HIGH;
}

u32 ChipSharp_Runtime_EspNowAddressLow(void)
{
    begin();
    return OWN_LOW;
}
