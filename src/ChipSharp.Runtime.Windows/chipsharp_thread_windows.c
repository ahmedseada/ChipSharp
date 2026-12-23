// ChipSharp runtime for Windows x64 programs: the Thread radio of the PC's stand-in (ChipSharp.Hardware's ThreadNetwork, the
// target's "thread" capability). A PC has no IEEE 802.15.4 radio: this is the port of the shared core
// (src/ChipSharp.Runtime.Shared/chipsharp_thread.c, whose top says what a port is) to a network that a script plays, with a
// trace of what the program and the network did, as the Bluetooth LE and ESP-NOW stand-ins have them
// (docs/hardware/thread.md, "On the PC"). Nothing is on the air. The linux-x64 runtime compiles this same file.
//
// Freestanding: no headers and no C runtime; the target's "link.imports" lists the kernel32 functions. No heap: the script
// and the line being written are static.
//
// Two environment variables, read at the program's first call of a member of ThreadNetwork:
//   CHIPSHARP_THREAD_SCRIPT  the network's script, a text file (at most SCRIPT_BYTES), read whole and checked then: a line
//                            that is not a step stops the program (FormatException). Not set: no network in reach, so an end
//                            device's Join finds none; Create still makes one, and this board leads it alone
//   CHIPSHARP_THREAD_TRACE   the trace, a text file made anew (or emptied), each line written as it happens; opened after the
//                            script was read and found good, and never the script itself. Not set: no trace, and no file
//
// The clock is the stand-in's own, in milliseconds, 0 at the start. State, IsConnected and Receive each move it 1 ms on, let
// the network take the steps whose time has come and then answer; Create, Join and JoinWithCode do the same again and again
// while they wait, so a wait of a minute is over at once. Nothing else moves it (not the PC's clock, not Timing's delays): the
// same program with the same script gives the same trace however busy the PC is.
//
// The script: "<ms> <step> [arguments]" a line, the words split by spaces (or tabs); LF or CR LF; an empty line, or one that
// starts with #, is skipped; a UTF-8 byte order mark is skipped. The times go up, from 0; those at 0 are taken at once. The
// steps:
//   keep                       only at 0: the board keeps a network from an earlier run, as after a restart
//   up                         the network is in reach from then on: who looks for it finds it
//   down                       it is not any more: an end device looks for it again, a router leads alone
//   accept <code>              someone lets in the board with this joining code (once the network is up)
//   joiner <code>              a board with this joining code comes, and looks for a network that lets it in until one answers
//   become child|router|leader the network makes a connected Router that
//   message <board> <from> <to> [bytes]
//                              board number <board>, 2 to 254, sends this board a message from its port <from> to the port <to>:
//                              bytes of two hex digits, or one text in double quotes; none is a message of no bytes
//   end                        the program ends there, exit code 0
//
// The trace: "<ms> <event>" a line, UTF-8, LF; a byte as two upper-case hex digits. What the program does: create "<name>",
// import <n> bytes, code of <n> characters, add a code of <n> characters, join as a sleepy end device|an end device|a router, leave, forget, open <port>,
// close, send <to> <port> [bytes]; what comes of it: state off|searching|child|router|leader; what the network does:
// "network " and the step (a code as its number of characters), with " refused (...)" or " dropped (...)" when it was;
// network took the code, network refused the code; board added, board refused (another code), no board added; end. Credentials and codes never show, only their lengths. An address is
// "board <n>" (this one is board 1), "all nodes", "all routers", or eight groups of hex digits.
//
// The boards' addresses are the stand-in's own: a mesh-local prefix (a unique local one, RFC 4193) of the letters "CSHARP",
// then the board's number.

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

// The shared core's functions for its port (chipsharp_thread.c).
void chipsharp_thread_changed(s32 state, const u8 *address);
void chipsharp_thread_admitted(s32 taken);
void chipsharp_thread_added(s32 what);
void chipsharp_thread_received(const u8 *from, s32 port, const u8 *data, s32 count);

// ThreadNetworkState's numbers, and ThreadRole's.
#define STATE_OFF 0
#define STATE_SEARCHING 1
#define STATE_CHILD 2
#define STATE_ROUTER 3
#define STATE_LEADER 4
#define ROLE_ROUTER 2

// The most bytes of a message and of the credentials, and a joining code's shortest and longest (chipsharp_thread.c).
#define MESSAGE_BYTES 1224
#define CREDENTIAL_BYTES 254
#define CODE_MINIMUM 6u
#define CODE_MAXIMUM 32u
// The boards the script names: this one is 1.
#define FIRST_BOARD 2
#define LAST_BOARD 254
// The longest script: a megabyte, in .bss, which Windows gives a page at a time when it is used.
#define SCRIPT_BYTES (1u << 20)
// A line of the trace, or a message: the longest is a send of MESSAGE_BYTES bytes, three characters each.
#define LINE_BYTES 4096u
// The longest path an environment variable holds, in UTF-16 code units with its 0.
#define PATH_UNITS 32768u
// How much of a path or a script's line a message shows (chipsharp_fail prints 900 bytes).
#define SHOWN_BYTES 300u

typedef enum
{
    STEP_KEEP,
    STEP_UP,
    STEP_DOWN,
    STEP_ACCEPT,
    STEP_JOINER,
    STEP_BECOME,
    STEP_MESSAGE,
    STEP_END,
} step_kind;

typedef struct
{
    unsigned long long time;
    step_kind kind;
    s32 state;                // become: ThreadNetworkState's number
    s32 board;                // message: who, from which of its ports, to which of this board's
    s32 from_port;
    s32 to_port;
    u8 bytes[MESSAGE_BYTES];  // a message's, or accept's and joiner's code in upper case
    s32 count;
} step;

static unsigned long long now;       // the stand-in's clock, ms
static HANDLE trace = 0;             // the trace file, or 0 for none

static char script[SCRIPT_BYTES];
static unsigned int script_count;    // bytes of it; 0 with no script
static unsigned int script_at;       // the start of the next line to read
static unsigned int script_line;     // that line's number, from 1
static step pending;                 // the next step, read but not taken
static int has_pending;

static s32 state;                    // what this board is in the network
static s32 role;                     // the program's last Join's
static int looking;                  // the radio is on, for the network the board keeps
static int leads;                    // the network was just made here: this board leads it, whoever else is in reach
static int in_reach;                 // the script's network
static int asking;                   // the radio is on, with a joining code
static u8 asked_code[CODE_MAXIMUM];
static s32 asked_count;
static u8 accepted_code[CODE_MAXIMUM];
static s32 accepted_count;           // 0: nobody lets a board in
static int adding;                   // this board lets one in
static u8 added_code[CODE_MAXIMUM];
static s32 added_count;
static u8 joiner_code[CODE_MAXIMUM];
static s32 joiner_count;             // 0: no board looks for a network that lets it in
static s32 open_port;                // 0 with none open

static u8 credentials[CREDENTIAL_BYTES];
static s32 credentials_count;        // 0: the board keeps no network

static WCHAR path[PATH_UNITS];
static WCHAR script_path[PATH_UNITS];

// Board <n>'s address: this, with n as its last byte. A unique local prefix (RFC 4193: 0xFD, then 40 bits and a subnet), here
// "CSHARP" and a 0, as a Thread network's mesh-local prefix is one.
static const u8 board_address[16] = { 0xFD, 'C', 'S', 'H', 'A', 'R', 'P', 0, 0, 0, 0, 0, 0, 0, 0, 0 };

// The extended PAN ID of the stand-in's own networks, by which it knows its own credentials again.
static const u8 own_network[8] = { 'C', 'h', 'i', 'p', 'S', 'h', 'P', 'C' };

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

// An address after a space: a board's number, a group's name, or its eight groups of hex digits.
static void put_address(line *l, const u8 *address)
{
    static const char digits[] = "0123456789abcdef";
    int board = 1;
    int group = address[0] == 0xFF && address[1] == 0x03; // the whole mesh's (realm-local scope): all nodes 1, all routers 2
    for (int i = 0; i < 15; i++)
    {
        board = board && address[i] == board_address[i];
        group = group && (i < 2 || address[i] == 0);
    }

    if (board && address[15] >= 1 && address[15] <= LAST_BOARD)
    {
        put(l, " board ");
        put_number(l, address[15]);
        return;
    }

    if (group && (address[15] == 1 || address[15] == 2))
    {
        put(l, address[15] == 1 ? " all nodes" : " all routers");
        return;
    }

    for (int i = 0; i < 8; i++)
    {
        unsigned int value = (unsigned int)address[i * 2] << 8 | address[i * 2 + 1];
        put_char(l, i == 0 ? ' ' : ':');
        for (int shift = value >= 0x1000u ? 12 : value >= 0x100u ? 8 : value >= 0x10u ? 4 : 0; shift >= 0; shift -= 4)
        {
            put_char(l, digits[value >> shift & 15u]);
        }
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

static void trace_text(const char *text)
{
    if (trace_start())
    {
        put(&traced, text);
        trace_end();
    }
}

// "<before><number><after>", e.g. "import 111 bytes".
static void trace_number(const char *before, s32 number, const char *after)
{
    if (trace_start())
    {
        put(&traced, before);
        put_number(&traced, (unsigned long long)number);
        put(&traced, after);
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

static const char *const step_names[] = { "keep", "up", "down", "accept", "joiner", "become", "message", "end" };
static const char *const state_names[] = { "off", "searching", "child", "router", "leader" };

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

// accept's or joiner's code, in upper case, as ThreadNetwork.JoinWithCode takes one.
static int parse_code(const char *word, unsigned int count, step *s)
{
    if (count < CODE_MINIMUM || count > CODE_MAXIMUM)
    {
        return 0;
    }

    for (unsigned int i = 0; i < count; i++)
    {
        char c = word[i] >= 'a' && word[i] <= 'z' ? (char)(word[i] - 32) : word[i];
        if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'Y')) || c == 'I' || c == 'O' || c == 'Q')
        {
            return 0;
        }

        s->bytes[i] = (u8)c;
    }

    s->count = (s32)count;
    return 1;
}

// A message's bytes: the rest of the line, one text in double quotes, or two hex digits a byte.
static int parse_bytes(const char *text, unsigned int count, unsigned int at, step *s, line *why)
{
    while (at < count && is_space(text[at]))
    {
        at++;
    }

    while (count > at && is_space(text[count - 1]))
    {
        count--;
    }

    if (at < count && text[at] == '"')
    {
        if (count - at < 2 || text[count - 1] != '"')
        {
            put(why, "a message's text ends with a double quote, and nothing comes after it");
            return 0;
        }

        if (count - at - 2 > MESSAGE_BYTES)
        {
            put(why, "a message has at most 1224 bytes");
            return 0;
        }

        for (unsigned int i = at + 1; i < count - 1; i++)
        {
            s->bytes[s->count++] = (u8)text[i];
        }

        return 1;
    }

    const char *word;
    unsigned int length;
    while ((length = next_word(text, count, &at, &word)) != 0)
    {
        int byte = length == 2 ? hex_byte(word) : -1;
        if (byte < 0)
        {
            put_char(why, '"');
            put_shown(why, word, length, 40);
            put(why, "\" is not a byte: a byte is two hex digits, and a text is in double quotes");
            return 0;
        }

        if (s->count == MESSAGE_BYTES)
        {
            put(why, "a message has at most 1224 bytes");
            return 0;
        }

        s->bytes[s->count++] = (u8)byte;
    }

    return 1;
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
    while (kind < 8 && !same_word(word, length, step_names[kind]))
    {
        kind++;
    }

    if (kind == 8)
    {
        put(why, "there is no step \"");
        put_shown(why, word, length, 40);
        put(why, "\" (the steps are keep, up, down, accept, joiner, become, message and end)");
        return 0;
    }

    s->time = time;
    s->kind = (step_kind)kind;
    s->count = 0;
    if (s->kind == STEP_KEEP && time != 0)
    {
        put(why, "keep says what the board kept before this run, so its time is 0");
        return 0;
    }

    if (s->kind == STEP_ACCEPT || s->kind == STEP_JOINER)
    {
        length = next_word(text, count, &at, &word);
        if (!parse_code(word, length, s))
        {
            put(why, step_names[kind]);
            put(why, " takes a joining code: 6 to 32 letters and digits, without I, O, Q and Z");
            return 0;
        }
    }
    else if (s->kind == STEP_BECOME)
    {
        length = next_word(text, count, &at, &word);
        s->state = STATE_CHILD;
        while (s->state <= STATE_LEADER && !same_word(word, length, state_names[s->state]))
        {
            s->state++;
        }

        if (s->state > STATE_LEADER)
        {
            put(why, "become takes child, router or leader");
            return 0;
        }
    }
    else if (s->kind == STEP_MESSAGE)
    {
        length = next_word(text, count, &at, &word);
        s->board = parse_number(word, length);
        length = next_word(text, count, &at, &word);
        s->from_port = parse_number(word, length);
        length = next_word(text, count, &at, &word);
        s->to_port = parse_number(word, length);
        if (s->board < FIRST_BOARD || s->board > LAST_BOARD || s->from_port < 1 || s->to_port < 1)
        {
            put(why, "message takes a board's number, 2 to 254 (this board is 1), the port it sends from and the port it sends "
                "to, each 1 to 65535");
            return 0;
        }

        return parse_bytes(text, count, at, s, why);
    }

    if (next_word(text, count, &at, &word) != 0)
    {
        put(why, step_names[kind]);
        put(why, s->kind == STEP_ACCEPT || s->kind == STEP_JOINER || s->kind == STEP_BECOME ? " takes nothing after that" : " takes nothing after it");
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
    put(&l, " of the Thread network's script (CHIPSHARP_THREAD_SCRIPT), \"");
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

#define SCRIPT_FILE "The Thread network's script (CHIPSHARP_THREAD_SCRIPT)"
#define TRACE_FILE "The Thread trace (CHIPSHARP_THREAD_TRACE)"

// The script, whole, into script; the file, still open.
static HANDLE read_script(void)
{
    // no other program may write it meanwhile, nor this one: a trace of the same name is refused (chipsharp_thread_port_begin)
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

static void board(s32 number, u8 *address)
{
    for (int i = 0; i < 16; i++)
    {
        address[i] = board_address[i];
    }

    address[15] = (u8)number;
}

static void become(s32 next)
{
    if (next != state)
    {
        u8 own[16];
        board(1, own);
        state = next;
        if (trace_start())
        {
            put(&traced, "state ");
            put(&traced, state_names[next]);
            trace_end();
        }

        chipsharp_thread_changed(next, own);
    }
}

static void put_record(u8 type, const u8 *data, s32 count)
{
    credentials[credentials_count++] = type;
    credentials[credentials_count++] = (u8)count;
    for (s32 i = 0; i < count; i++)
    {
        credentials[credentials_count++] = data[i];
    }
}

// The credentials of a network of the stand-in's own, as an operational dataset (OpenThread's include/openthread/dataset.h),
// kept. Its network key record (type 5) is empty: a board's own software refuses such a dataset (a key has 16 bytes), so text
// from a PC program never starts a real network, with a key everyone could know.
static void keep_own_network(const u8 *name, s32 count)
{
    static const u8 timestamp[8] = { 0, 0, 0, 0, 0, 1, 0, 0 }; // second 1
    static const u8 channel[3] = { 0, 0, 15 };                 // page 0, channel 15
    static const u8 pan_id[2] = { 'C', 'S' };
    credentials_count = 0;
    put_record(14, timestamp, 8);
    put_record(0, channel, 3);
    put_record(1, pan_id, 2);
    put_record(2, own_network, 8);
    put_record(3, name, count);
    put_record(5, 0, 0);
    put_record(7, board_address, 8);
}

// The record of this type in the dataset, or 0; the core has checked that its records are whole.
static const u8 *record(const u8 *data, s32 count, u8 type)
{
    for (s32 at = 0; at < count; at += 2 + data[at + 1])
    {
        if (data[at] == type)
        {
            return data + at;
        }
    }

    return 0;
}

static int same_code(const u8 *a, s32 a_count, const u8 *b, s32 b_count)
{
    int same = a_count == b_count;
    for (s32 i = 0; same && i < a_count; i++)
    {
        same = a[i] == b[i];
    }

    return same;
}

static void take(const step *s)
{
    if (s->kind == STEP_MESSAGE)
    {
        int here = state >= STATE_CHILD;
        int open = here && s->to_port == open_port;
        if (trace_start())
        {
            put(&traced, "network message board ");
            put_number(&traced, (unsigned long long)s->board);
            put_char(&traced, ' ');
            put_number(&traced, (unsigned long long)s->from_port);
            put_char(&traced, ' ');
            put_number(&traced, (unsigned long long)s->to_port);
            put_hex_bytes(&traced, s->bytes, s->count);
            put(&traced, !here ? " dropped (not connected)" : !open ? " dropped (port not open)" : "");
            trace_end();
        }

        if (open)
        {
            u8 from[16];
            board(s->board, from);
            chipsharp_thread_received(from, s->from_port, s->bytes, s->count);
        }

        return;
    }

    if (s->kind == STEP_ACCEPT)
    {
        trace_number("network accept a code of ", s->count, " characters");
        for (s32 i = 0; i < s->count; i++)
        {
            accepted_code[i] = s->bytes[i];
        }

        accepted_count = s->count;
        return;
    }

    if (s->kind == STEP_JOINER)
    {
        trace_number("network joiner with a code of ", s->count, " characters");
        for (s32 i = 0; i < s->count; i++)
        {
            joiner_code[i] = s->bytes[i];
        }

        joiner_count = s->count;
        return;
    }

    if (s->kind == STEP_BECOME)
    {
        const char *why = state < STATE_CHILD ? " refused (not connected)" : role != ROLE_ROUTER ? " refused (an end device)" : 0;
        if (trace_start())
        {
            put(&traced, "network become ");
            put(&traced, state_names[s->state]);
            put(&traced, why != 0 ? why : "");
            trace_end();
        }

        if (why == 0)
        {
            become(s->state);
        }

        return;
    }

    if (s->kind == STEP_END)
    {
        trace_text("end");
        ExitProcess(0);
    }

    if (s->kind == STEP_KEEP)
    {
        trace_text("network keep");
        keep_own_network((const u8 *)"Kept", 4);
        return;
    }

    in_reach = s->kind == STEP_UP;
    trace_text(in_reach ? "network up" : "network down");
    if (!in_reach && state >= STATE_CHILD)
    {
        become(role == ROLE_ROUTER ? STATE_LEADER : STATE_SEARCHING);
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

// ---- The port (see chipsharp_thread.c) ---------------------------------------------------------------------------------

void chipsharp_thread_port_begin(void)
{
    HANDLE script_file = 0;
    if (variable(L"CHIPSHARP_THREAD_SCRIPT", script_path))
    {
        script_file = read_script();
        check_script();
    }

    // made while the script is open and shared for reading only, so that Windows refuses a trace that is the script, under
    // whatever name, before it empties it; Linux has no such sharing, so the same path is refused here
    if (variable(L"CHIPSHARP_THREAD_TRACE", path))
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

void chipsharp_thread_port_poll(void)
{
    now++;
    take_steps();
    if (looking && state == STATE_SEARCHING)
    {
        if (leads || (role == ROLE_ROUTER && !in_reach))
        {
            leads = 0;
            become(STATE_LEADER);
        }
        else if (in_reach)
        {
            become(STATE_CHILD);
        }
    }
    else if (asking && in_reach && accepted_count > 0)
    {
        int same = same_code(asked_code, asked_count, accepted_code, accepted_count);
        asking = 0;
        trace_text(same ? "network took the code" : "network refused the code");
        if (same)
        {
            keep_own_network((const u8 *)"Joined", 6);
        }

        chipsharp_thread_admitted(same);
    }

    if (adding && state >= STATE_CHILD && joiner_count > 0)
    {
        // the board that came has its answer either way, and is gone
        int same = same_code(joiner_code, joiner_count, added_code, added_count);
        joiner_count = 0;
        adding = !same;
        trace_text(same ? "board added" : "board refused (another code)");
        chipsharp_thread_added(same ? 1 : 2);
    }
}

void chipsharp_thread_port_wait(void)
{
    chipsharp_thread_port_poll();
}

u32 chipsharp_thread_port_now(void)
{
    return (u32)now;
}

s32 chipsharp_thread_port_credentials(u8 *data)
{
    for (s32 i = 0; data != 0 && i < credentials_count; i++)
    {
        data[i] = credentials[i];
    }

    return credentials_count;
}

s32 chipsharp_thread_port_create(const u8 *name, s32 count)
{
    if (trace_start())
    {
        put(&traced, "create \"");
        for (s32 i = 0; i < count; i++)
        {
            put_char(&traced, (char)name[i]);
        }

        put_char(&traced, '"');
        trace_end();
    }

    keep_own_network(name, count);
    leads = 1;
    return 1;
}

s32 chipsharp_thread_port_import(const u8 *data, s32 count)
{
    // a network's key has 16 bytes; the stand-in's own networks have none (keep_own_network)
    const u8 *key = record(data, count, 5);
    const u8 *network = record(data, count, 2);
    int good = key[1] == 16;
    if (key[1] == 0)
    {
        good = 1;
        for (int i = 0; i < 8; i++)
        {
            good = good && network[2 + i] == own_network[i];
        }
    }

    trace_number("import ", count, good ? " bytes" : " bytes refused (no network key)");
    for (s32 i = 0; good && i < count; i++)
    {
        credentials[i] = data[i];
    }

    credentials_count = good ? count : 0;
    return good;
}

void chipsharp_thread_port_forget(void)
{
    trace_text("forget");
    for (s32 i = 0; i < CREDENTIAL_BYTES; i++)
    {
        credentials[i] = 0;
    }

    credentials_count = 0;
    leads = 0;
}

s32 chipsharp_thread_port_start(s32 wanted)
{
    static const char *const joins[] = { "join as a sleepy end device", "join as an end device", "join as a router" };
    trace_text(joins[wanted]);
    role = wanted;
    looking = 1;
    if (state == STATE_OFF)
    {
        become(STATE_SEARCHING);
    }
    else if (state > STATE_CHILD && wanted != ROLE_ROUTER)
    {
        // a router that becomes an end device: under another router when there is one
        become(in_reach ? STATE_CHILD : STATE_SEARCHING);
    }

    return 1;
}

void chipsharp_thread_port_stop(void)
{
    trace_text("leave");
    looking = 0;
    become(STATE_OFF);
}

s32 chipsharp_thread_port_admit(const u8 *code, s32 count)
{
    trace_number("code of ", count, " characters");
    for (s32 i = 0; i < count; i++)
    {
        asked_code[i] = code[i];
    }

    asked_count = count;
    asking = 1;
    become(STATE_SEARCHING);
    return 1;
}

void chipsharp_thread_port_admit_stop(void)
{
    asking = 0;
    become(STATE_OFF);
}

s32 chipsharp_thread_port_add(const u8 *code, s32 count)
{
    trace_number("add a code of ", count, " characters");
    for (s32 i = 0; i < count; i++)
    {
        added_code[i] = code[i];
    }

    added_count = count;
    adding = 1;
    return 1;
}

void chipsharp_thread_port_add_stop(void)
{
    if (adding)
    {
        trace_text("no board added");
    }

    adding = 0;
}

s32 chipsharp_thread_port_open(s32 port)
{
    trace_number("open ", port, "");
    open_port = port;
    return 1;
}

void chipsharp_thread_port_close(void)
{
    trace_text("close");
    open_port = 0;
}

s32 chipsharp_thread_port_send(const u8 *to, s32 port, const u8 *data, s32 count)
{
    if (trace_start())
    {
        put(&traced, "send");
        put_address(&traced, to);
        put_char(&traced, ' ');
        put_number(&traced, (unsigned long long)port);
        put_hex_bytes(&traced, data, count);
        trace_end();
    }

    // a message to the board itself comes back to it
    int own = port == open_port;
    for (int i = 0; own && i < 16; i++)
    {
        own = to[i] == (i < 15 ? board_address[i] : 1);
    }

    if (own)
    {
        chipsharp_thread_received(to, open_port, data, count);
    }

    return 1;
}

void chipsharp_thread_port_lock(void)
{
    // one thread: the network's steps run inside the program's own calls
}

void chipsharp_thread_port_unlock(void)
{
}
