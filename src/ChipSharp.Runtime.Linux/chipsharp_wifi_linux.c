// ChipSharp runtime for Linux x86-64 programs: Wi-Fi (ChipSharp.Hardware.Wifi), the target's "wifi" capability, the twin
// of the windows-x64 runtime's chipsharp_wifi.c. A PC joins no network for a program: its Wi-Fi is the PC's own network
// connection.
//
// Freestanding: no headers and no C library; the system calls are chipsharp_runtime_linux.c's.
//
//   ChipSharp_Runtime_WifiConnect     Wifi.Connect: the network's name and password are not used; 1 as soon as the PC
//                                     has a working connection (a primary address, below), looked for every 250 ms
//                                     until the timeout has passed; else 0
//   ChipSharp_Runtime_WifiConnected   Wifi.IsConnected: a Connect gave 1 and no Disconnect came since, and the PC still
//                                     has its connection (looked for again)
//   ChipSharp_Runtime_WifiAddress     Wifi.Address: then the PC's primary IPv4 address (looked for again), else 0
//   ChipSharp_Runtime_WifiDisconnect  Wifi.Disconnect: the program forgets its connection; the PC's own stays as it is
//
// The PC's primary IPv4 address, as on Windows the one of the adapter the default route goes through: of the IPv4
// default routes in /proc/net/route (destination 0.0.0.0, up, through a gateway), the one with the lowest metric (the
// first of those equal); its interface's IPv4 address (SIOCGIFADDR) when the interface is up and running
// (SIOCGIFFLAGS), the first byte in the highest 8 bits (192.168.1.42 is 3232235818); 0 when there is none (no network,
// or only the loopback).

#define SYS_READ 0
#define SYS_CLOSE 3
#define SYS_NANOSLEEP 35
#define SYS_SOCKET 41
#define SYS_IOCTL 16
#define SYS_CLOCK_GETTIME 228
#define SYS_OPENAT 257

#define AT_FDCWD (-100)
#define O_CLOEXEC 02000000
#define AF_INET 2
#define SOCK_DGRAM 2
#define SOCK_CLOEXEC 02000000
#define SIOCGIFFLAGS 0x8913
#define SIOCGIFADDR 0x8915
#define IFF_UP 0x1
#define IFF_RUNNING 0x40
#define RTF_UP 0x1
#define RTF_GATEWAY 0x2
#define CLOCK_MONOTONIC 1

// How often Connect looks for the PC's connection while it waits.
#define WIFI_POLL_MILLISECONDS 250u

// The routing table read at once (a line is about 128 bytes: room for a few hundred routes).
#define ROUTES_BYTES 32768

long chipsharp_linux_syscall(long number, long a, long b, long c, long d, long e, long f);

// struct ifreq: the interface's name, then (here) its address or its flags.
typedef struct
{
    char name[16];
    union
    {
        struct
        {
            unsigned short family;
            unsigned short port;
            unsigned char address[4]; // its bytes in their order: 192, 168, 1, 42
            unsigned char zero[8];
        } in;
        short flags;
        unsigned char room[24];
    } u;
} interface_request;

static char routes[ROUTES_BYTES + 1];

// 1 from a Connect that gave 1 until Disconnect (or the next Connect).
static int wifi_joined;

static unsigned long long milliseconds(void)
{
    long long now[2] = {0, 0};
    chipsharp_linux_syscall(SYS_CLOCK_GETTIME, CLOCK_MONOTONIC, (long)now, 0, 0, 0, 0);
    return (unsigned long long)now[0] * 1000u + (unsigned long long)now[1] / 1000000u;
}

static void sleep_for(unsigned long long ms)
{
    long long wait[2] = {(long long)(ms / 1000u), (long long)(ms % 1000u) * 1000000};
    chipsharp_linux_syscall(SYS_NANOSLEEP, (long)wait, 0, 0, 0, 0, 0);
}

static int hex_digit(char c)
{
    return c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
}

// The next field of a line (fields split by tabs or spaces); 0 at the line's end.
static const char *field(const char **at, int *length)
{
    const char *c = *at;
    while (*c == ' ' || *c == '\t')
    {
        c++;
    }

    if (*c == '\n' || *c == 0)
    {
        *at = c;
        return 0;
    }

    const char *start = c;
    while (*c != ' ' && *c != '\t' && *c != '\n' && *c != 0)
    {
        c++;
    }

    *length = (int)(c - start);
    *at = c;
    return start;
}

static unsigned long hex_value(const char *text, int length)
{
    unsigned long value = 0;
    for (int i = 0; i < length && hex_digit(text[i]) >= 0; i++)
    {
        value = value << 4 | (unsigned long)hex_digit(text[i]);
    }

    return value;
}

static unsigned long decimal_value(const char *text, int length)
{
    unsigned long value = 0;
    for (int i = 0; i < length && text[i] >= '0' && text[i] <= '9'; i++)
    {
        value = value * 10 + (unsigned long)(text[i] - '0');
    }

    return value;
}

// The address of the interface named name, when it is up and running; 0 otherwise.
static unsigned int interface_address(const char *name, int length)
{
    if (length <= 0 || length >= 16)
    {
        return 0;
    }

    long socket = chipsharp_linux_syscall(SYS_SOCKET, AF_INET, SOCK_DGRAM | SOCK_CLOEXEC, 0, 0, 0, 0);
    if (socket < 0)
    {
        return 0;
    }

    interface_request request;
    for (int i = 0; i < (int)sizeof request; i++)
    {
        ((char *)&request)[i] = 0;
    }

    for (int i = 0; i < length; i++)
    {
        request.name[i] = name[i];
    }

    unsigned int address = 0;
    if (chipsharp_linux_syscall(SYS_IOCTL, socket, SIOCGIFFLAGS, (long)&request, 0, 0, 0) == 0
        && (request.u.flags & (IFF_UP | IFF_RUNNING)) == (IFF_UP | IFF_RUNNING)
        && chipsharp_linux_syscall(SYS_IOCTL, socket, SIOCGIFADDR, (long)&request, 0, 0, 0) == 0
        && request.u.in.family == AF_INET)
    {
        const unsigned char *b = request.u.in.address;
        address = (unsigned int)b[0] << 24 | (unsigned int)b[1] << 16 | (unsigned int)b[2] << 8 | b[3];
    }

    chipsharp_linux_syscall(SYS_CLOSE, socket, 0, 0, 0, 0, 0);
    return address;
}

static unsigned int primary_address(void)
{
    long file = chipsharp_linux_syscall(SYS_OPENAT, AT_FDCWD, (long)"/proc/net/route", O_CLOEXEC, 0, 0, 0);
    if (file < 0)
    {
        return 0;
    }

    long count = 0;
    while (count < ROUTES_BYTES)
    {
        long got = chipsharp_linux_syscall(SYS_READ, file, (long)(routes + count), ROUTES_BYTES - count, 0, 0, 0);
        if (got <= 0)
        {
            break;
        }

        count += got;
    }

    chipsharp_linux_syscall(SYS_CLOSE, file, 0, 0, 0, 0, 0);
    routes[count] = 0;

    // "Iface Destination Gateway Flags RefCnt Use Metric Mask MTU Window IRTT", a line each, after the heading
    const char *line = routes;
    while (*line != 0 && *line != '\n')
    {
        line++;
    }

    unsigned int best = 0;
    unsigned long best_metric = 0;
    while (*line == '\n')
    {
        line++;
        const char *at = line;
        int lengths[7] = {0};
        const char *fields[7] = {0};
        int got = 0;
        while (got < 7 && (fields[got] = field(&at, &lengths[got])) != 0)
        {
            got++;
        }

        while (*at != 0 && *at != '\n')
        {
            at++;
        }

        line = at;
        if (got < 7 || hex_value(fields[1], lengths[1]) != 0)
        {
            continue; // not a default route
        }

        unsigned long flags = hex_value(fields[3], lengths[3]);
        unsigned long metric = decimal_value(fields[6], lengths[6]);
        if ((flags & (RTF_UP | RTF_GATEWAY)) != (RTF_UP | RTF_GATEWAY) || (best != 0 && metric >= best_metric))
        {
            continue;
        }

        unsigned int address = interface_address(fields[0], lengths[0]);
        if (address != 0)
        {
            best = address;
            best_metric = metric;
        }
    }

    return best;
}

int ChipSharp_Runtime_WifiConnect(const unsigned char *name, int name_count, const unsigned char *password,
                                  int password_count, int timeout)
{
    (void)name;
    (void)name_count;
    (void)password;
    (void)password_count;

    // a Connect while connected leaves that network first: here, forgets it
    wifi_joined = 0;
    unsigned long long start = milliseconds();
    unsigned long long limit = timeout > 0 ? (unsigned long long)timeout : 0;
    for (;;)
    {
        if (primary_address() != 0)
        {
            wifi_joined = 1;
            return 1;
        }

        unsigned long long waited = milliseconds() - start;
        if (waited >= limit)
        {
            return 0;
        }

        unsigned long long left = limit - waited;
        sleep_for(left < WIFI_POLL_MILLISECONDS ? left : WIFI_POLL_MILLISECONDS);
    }
}

int ChipSharp_Runtime_WifiConnected(void)
{
    return wifi_joined && primary_address() != 0;
}

unsigned int ChipSharp_Runtime_WifiAddress(void)
{
    return wifi_joined ? primary_address() : 0;
}

void ChipSharp_Runtime_WifiDisconnect(void)
{
    wifi_joined = 0;
}
