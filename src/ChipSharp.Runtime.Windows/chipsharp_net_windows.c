// ChipSharp runtime for Windows x64 programs: the IP stack under ChipSharp.Hardware's Net (the target's "net"
// capability), Windows' own sockets, Winsock 2 (ws2_32.dll). This is the port of the shared core
// (src/ChipSharp.Runtime.Shared/chipsharp_net.c, whose top says what a port is): every function returns at once, its
// sockets non-blocking (FIONBIO), but chipsharp_net_port_wait (select) and chipsharp_net_port_resolve (getaddrinfo).
//
// Freestanding: no headers and no C runtime; the target's "link.imports" lists the ws2_32 and kernel32 functions, which
// a program imports only when it calls Net. The declarations below are the Windows SDK's (winsock2.h, ws2tcpip.h,
// winerror.h), with the offsets of x64 checked; the values as in MinGW-w64's copies of those headers
// (D:\Tools\zig\lib\libc\include\any-windows-any in zig 0.17.1: winsock2.h lines 65-76 FIONREAD and FIONBIO, 92-97,
// 185-186, 229 the protocols, types and AF_INET, 196 SO_BROADCAST, 210 SO_ERROR, 306 SOL_SOCKET, 311 MSG_PEEK;
// psdk_inc/_fd_types.h lines 13-24 fd_set; ws2tcpip.h lines 165-174 ADDRINFOA; winerror.h lines 2794-2863 the WSA error
// codes) and Microsoft's "Windows Sockets Error Codes"
// (https://learn.microsoft.com/en-us/windows/win32/winsock/windows-sockets-error-codes-2).
//
// What the PC does that a chip does not:
//   - no network to join: the PC's is always there (and its loopback, 127.0.0.1, without one), so Net works without
//     Wifi.Connect and never says NoNetwork for that
//   - a listener (Listen), and a UDP socket on a port of its own (OpenUdp(port)), are on the PC itself, 127.0.0.1, unless
//     the environment variable CHIPSHARP_NET_LISTEN is "any" (every interface): Windows' firewall asks the user, in a
//     window, the first time a program listens for other machines, and each test builds a new program. A UDP socket on
//     port 0 (a client's) is on every interface, so that it sends anywhere
//   - names: getaddrinfo, which has no timeout of its own: Resolve waits as long as Windows does (a missing name took 71
//     ms here, offline it may take seconds). Its names are the ANSI code page's: plain ASCII names
//   - a refused connection to 127.0.0.1 is known only after about 2 seconds (Windows sends the SYN again: 2,062 ms here)
//   - a UDP socket whose datagram met a closed port gets WSAECONNRESET at its next recvfrom (the ICMP port unreachable);
//     that is "nothing now", as a chip's stack drops it. A datagram longer than the buffer is WSAEMSGSIZE, the buffer
//     filled with its first part: its length, the rest dropped, as recvfrom does elsewhere

typedef __UINT8_TYPE__ u8;
typedef __INT32_TYPE__ s32;
typedef __UINT32_TYPE__ u32;
typedef __UINTPTR_TYPE__ uptr;
typedef unsigned long long SOCKET;
typedef unsigned long DWORD;
typedef __WCHAR_TYPE__ WCHAR;

typedef struct
{
    unsigned short sin_family;
    unsigned short sin_port;   // big-endian
    u8 sin_addr[4];            // the address's bytes in their order: 10, 0, 2, 2
    u8 sin_zero[8];
} SOCKADDR_IN;

typedef struct
{
    unsigned int fd_count;
    SOCKET fd_array[64];       // FD_SETSIZE
} FD_SET;

typedef struct
{
    long tv_sec;               // Windows' long: 32 bits
    long tv_usec;
} TIMEVAL;

typedef struct ADDRINFOA
{
    int ai_flags;
    int ai_family;
    int ai_socktype;
    int ai_protocol;
    unsigned long long ai_addrlen;
    char *ai_canonname;
    SOCKADDR_IN *ai_addr;
    struct ADDRINFOA *ai_next;
} ADDRINFOA;

_Static_assert(sizeof(SOCKADDR_IN) == 16, "sockaddr_in");
_Static_assert(__builtin_offsetof(FD_SET, fd_array) == 8, "fd_set");
_Static_assert(__builtin_offsetof(ADDRINFOA, ai_addr) == 32, "ADDRINFOA");
_Static_assert(__builtin_offsetof(ADDRINFOA, ai_next) == 40, "ADDRINFOA");
_Static_assert(sizeof(TIMEVAL) == 8, "timeval");

__declspec(dllimport) int __stdcall WSAStartup(unsigned short version, void *data);
__declspec(dllimport) int __stdcall WSAGetLastError(void);
__declspec(dllimport) SOCKET __stdcall socket(int family, int type, int protocol);
__declspec(dllimport) int __stdcall closesocket(SOCKET s);
__declspec(dllimport) int __stdcall connect(SOCKET s, const SOCKADDR_IN *name, int length);
__declspec(dllimport) int __stdcall bind(SOCKET s, const SOCKADDR_IN *name, int length);
__declspec(dllimport) int __stdcall listen(SOCKET s, int backlog);
__declspec(dllimport) SOCKET __stdcall accept(SOCKET s, SOCKADDR_IN *address, int *length);
__declspec(dllimport) int __stdcall send(SOCKET s, const char *data, int count, int flags);
__declspec(dllimport) int __stdcall recv(SOCKET s, char *data, int count, int flags);
__declspec(dllimport) int __stdcall sendto(SOCKET s, const char *data, int count, int flags, const SOCKADDR_IN *to,
                                           int length);
__declspec(dllimport) int __stdcall recvfrom(SOCKET s, char *data, int count, int flags, SOCKADDR_IN *from, int *length);
__declspec(dllimport) int __stdcall select(int ignored, FD_SET *read, FD_SET *write, FD_SET *error,
                                           const TIMEVAL *timeout);
__declspec(dllimport) int __stdcall ioctlsocket(SOCKET s, long command, unsigned long *argument);
__declspec(dllimport) int __stdcall getsockopt(SOCKET s, int level, int name, char *value, int *length);
__declspec(dllimport) int __stdcall setsockopt(SOCKET s, int level, int name, const char *value, int length);
__declspec(dllimport) int __stdcall getaddrinfo(const char *node, const char *service, const ADDRINFOA *hints,
                                                ADDRINFOA **result);
__declspec(dllimport) void __stdcall freeaddrinfo(ADDRINFOA *list);
__declspec(dllimport) unsigned long long __stdcall GetTickCount64(void);
__declspec(dllimport) DWORD __stdcall GetEnvironmentVariableW(const WCHAR *name, WCHAR *buffer, DWORD size);

#define INVALID_SOCKET (~(SOCKET)0)
#define SOCKET_ERROR (-1)
#define AF_INET 2
#define SOCK_STREAM 1
#define SOCK_DGRAM 2
#define IPPROTO_TCP 6
#define IPPROTO_UDP 17
#define SOL_SOCKET 0xffff
#define SO_BROADCAST 0x0020
#define SO_ERROR 0x1007
#define MSG_PEEK 0x2
#define FIONBIO ((long)0x8004667Eu)      // _IOW('f', 126, u_long)
#define FIONREAD ((long)0x4004667Fu)     // _IOR('f', 127, u_long)
#define BACKLOG 16                       // connections that wait for Accept

#define WSAEACCES 10013
#define WSAEMFILE 10024
#define WSAEWOULDBLOCK 10035
#define WSAEMSGSIZE 10040
#define WSAEADDRINUSE 10048
#define WSAEADDRNOTAVAIL 10049
#define WSAENETDOWN 10050
#define WSAENETUNREACH 10051
#define WSAENETRESET 10052
#define WSAECONNABORTED 10053
#define WSAECONNRESET 10054
#define WSAENOBUFS 10055
#define WSAENOTCONN 10057
#define WSAESHUTDOWN 10058
#define WSAETIMEDOUT 10060
#define WSAECONNREFUSED 10061
#define WSAEHOSTUNREACH 10065
#define WSAHOST_NOT_FOUND 11001
#define WSATRY_AGAIN 11002
#define WSANO_DATA 11004

// NetError's numbers (chipsharp_net.c).
#define NET_TIMEOUT 1
#define NET_NOT_FOUND 2
#define NET_REFUSED 3
#define NET_UNREACHABLE 4
#define NET_CLOSED 5
#define NET_NO_NETWORK 6
#define NET_NO_SOCKET 7
#define NET_IN_USE 8
#define NET_FAILED 10

// The most bytes of a host's name (ChipSharp.Library's limit), and its NUL.
#define NAME_BYTES 253

// WSAStartup's WSADATA (408 bytes on x64), which nothing here reads.
static unsigned long long wsa_data[64];

// CHIPSHARP_NET_LISTEN: 0 not read yet, 1 the PC itself (127.0.0.1), 2 every interface ("any").
static int listen_on;

// A Winsock error as NetError's number, negated (chipsharp_net.c's port convention).
static s32 net_error(int error)
{
    switch (error)
    {
        case WSAEWOULDBLOCK:
        case WSAETIMEDOUT:
        case WSATRY_AGAIN:
            return -NET_TIMEOUT;
        case WSAHOST_NOT_FOUND:
        case WSANO_DATA:
            return -NET_NOT_FOUND;
        case WSAECONNREFUSED:
            return -NET_REFUSED;
        case WSAENETUNREACH:
        case WSAEHOSTUNREACH:
        case WSAEADDRNOTAVAIL:
            return -NET_UNREACHABLE;
        case WSAECONNRESET:
        case WSAECONNABORTED:
        case WSAENETRESET:
        case WSAESHUTDOWN:
        case WSAENOTCONN:
            return -NET_CLOSED;
        case WSAENETDOWN:
            return -NET_NO_NETWORK;
        case WSAEMFILE:
        case WSAENOBUFS:
            return -NET_NO_SOCKET;
        case WSAEADDRINUSE:
        case WSAEACCES: // a bind to a port Windows keeps (netsh int ipv4 show excludedportrange) or another's
            return -NET_IN_USE;
        default:
            return -NET_FAILED;
    }
}

// The last Winsock error, as above.
static s32 last(void)
{
    return net_error(WSAGetLastError());
}

static SOCKADDR_IN address_of(u32 address, s32 port)
{
    SOCKADDR_IN in = { 0 };
    in.sin_family = AF_INET;
    in.sin_port = (unsigned short)((port & 0xff) << 8 | (port >> 8 & 0xff));
    in.sin_addr[0] = (u8)(address >> 24);
    in.sin_addr[1] = (u8)(address >> 16);
    in.sin_addr[2] = (u8)(address >> 8);
    in.sin_addr[3] = (u8)address;
    return in;
}

static void from_address(const SOCKADDR_IN *in, u32 *address, s32 *port)
{
    *address = (u32)in->sin_addr[0] << 24 | (u32)in->sin_addr[1] << 16 | (u32)in->sin_addr[2] << 8 | in->sin_addr[3];
    *port = (s32)((in->sin_port & 0xff) << 8 | (in->sin_port >> 8 & 0xff));
}

// Where a listener, or a UDP socket on a port of its own, is: 127.0.0.1 unless CHIPSHARP_NET_LISTEN is "any" (any
// case), then 0.0.0.0 (every interface).
static u32 server_address(void)
{
    if (listen_on == 0)
    {
        WCHAR value[8];
        DWORD units = GetEnvironmentVariableW(L"CHIPSHARP_NET_LISTEN", value, 8);
        listen_on = units == 3 && (value[0] | 0x20) == 'a' && (value[1] | 0x20) == 'n' && (value[2] | 0x20) == 'y' ? 2 : 1;
    }

    return listen_on == 2 ? 0u : 0x7F000001u;
}

s32 chipsharp_net_port_begin(void)
{
    return WSAStartup(0x0202, wsa_data) == 0 ? 0 : -NET_FAILED;
}

u32 chipsharp_net_port_now(void)
{
    return (u32)GetTickCount64();
}

s32 chipsharp_net_port_can_wait(void)
{
    // Interrupts.Off does nothing on a PC (chipsharp_runtime.c)
    return 1;
}

s32 chipsharp_net_port_resolve(const u8 *name, s32 count, u32 *address, s32 timeout)
{
    (void)timeout; // getaddrinfo has none
    char text[NAME_BYTES + 1];
    if (count < 1 || count > NAME_BYTES)
    {
        return -NET_NOT_FOUND;
    }

    for (s32 i = 0; i < count; i++)
    {
        text[i] = (char)name[i];
    }

    text[count] = 0;
    ADDRINFOA hints = { 0 };
    hints.ai_family = AF_INET;
    hints.ai_socktype = SOCK_STREAM;
    ADDRINFOA *list = 0;
    int result = getaddrinfo(text, 0, &hints, &list);
    if (result != 0)
    {
        return net_error(result);
    }

    s32 port = 0;
    *address = 0;
    for (const ADDRINFOA *a = list; a != 0; a = a->ai_next)
    {
        if (a->ai_family == AF_INET && a->ai_addr != 0 && a->ai_addrlen >= sizeof(SOCKADDR_IN))
        {
            from_address(a->ai_addr, address, &port);
            break;
        }
    }

    freeaddrinfo(list);
    return *address != 0 ? 0 : -NET_NOT_FOUND;
}

s32 chipsharp_net_port_open(s32 udp, uptr *handle)
{
    SOCKET s = socket(AF_INET, udp ? SOCK_DGRAM : SOCK_STREAM, udp ? IPPROTO_UDP : IPPROTO_TCP);
    if (s == INVALID_SOCKET)
    {
        return last();
    }

    unsigned long on = 1;
    int broadcast = 1;
    if (ioctlsocket(s, FIONBIO, &on) != 0
        || (udp && setsockopt(s, SOL_SOCKET, SO_BROADCAST, (const char *)&broadcast, sizeof broadcast) != 0))
    {
        s32 error = last();
        closesocket(s);
        return error;
    }

    *handle = (uptr)s;
    return 0;
}

s32 chipsharp_net_port_connect(uptr handle, u32 address, s32 port)
{
    SOCKADDR_IN to = address_of(address, port);
    if (connect((SOCKET)handle, &to, sizeof to) == 0)
    {
        return 0;
    }

    int error = WSAGetLastError();
    return error == WSAEWOULDBLOCK ? 1 : net_error(error);
}

s32 chipsharp_net_port_wait(uptr handle, s32 what, s32 timeout)
{
    FD_SET ready = { 1, { (SOCKET)handle } };
    FD_SET failed = { 1, { (SOCKET)handle } };
    TIMEVAL time = { timeout / 1000, timeout % 1000 * 1000 };

    // a connect that failed is in the error set, not the write set (select's documentation, "exceptfds")
    int result = what == 1 ? select(0, &ready, 0, 0, &time) : select(0, 0, &ready, &failed, &time);
    if (result == SOCKET_ERROR)
    {
        return last();
    }

    return result > 0 ? 1 : 0;
}

s32 chipsharp_net_port_result(uptr handle)
{
    int error = 0;
    int length = sizeof error;
    if (getsockopt((SOCKET)handle, SOL_SOCKET, SO_ERROR, (char *)&error, &length) != 0)
    {
        return last();
    }

    return error == 0 ? 0 : net_error(error);
}

s32 chipsharp_net_port_listen(uptr handle, s32 port)
{
    SOCKADDR_IN at = address_of(server_address(), port);
    if (bind((SOCKET)handle, &at, sizeof at) != 0 || listen((SOCKET)handle, BACKLOG) != 0)
    {
        return last();
    }

    return 0;
}

s32 chipsharp_net_port_accept(uptr handle, uptr *accepted, u32 *address, s32 *port)
{
    SOCKADDR_IN from = { 0 };
    int length = sizeof from;
    SOCKET s = accept((SOCKET)handle, &from, &length);
    if (s == INVALID_SOCKET)
    {
        return last();
    }

    // non-blocking as the listener is (accept gives its properties), and said again
    unsigned long on = 1;
    ioctlsocket(s, FIONBIO, &on);
    *accepted = (uptr)s;
    from_address(&from, address, port);
    return 0;
}

s32 chipsharp_net_port_send(uptr handle, const u8 *data, s32 count)
{
    int sent = send((SOCKET)handle, (const char *)data, count, 0);
    if (sent >= 0)
    {
        return sent;
    }

    int error = WSAGetLastError();
    return error == WSAEWOULDBLOCK ? 0 : net_error(error);
}

s32 chipsharp_net_port_recv(uptr handle, u8 *data, s32 count, s32 peek)
{
    int got = recv((SOCKET)handle, (char *)data, count, peek ? MSG_PEEK : 0);
    return got >= 0 ? got : last();
}

s32 chipsharp_net_port_available(uptr handle)
{
    unsigned long count = 0;
    if (ioctlsocket((SOCKET)handle, FIONREAD, &count) != 0)
    {
        return last();
    }

    return count > 0x7FFFFFFFul ? 0x7FFFFFFF : (s32)count;
}

s32 chipsharp_net_port_bind(uptr handle, s32 port)
{
    SOCKADDR_IN at = address_of(port == 0 ? 0u : server_address(), port);
    return bind((SOCKET)handle, &at, sizeof at) == 0 ? 0 : last();
}

s32 chipsharp_net_port_sendto(uptr handle, u32 address, s32 port, const u8 *data, s32 count)
{
    SOCKADDR_IN to = address_of(address, port);
    int sent = sendto((SOCKET)handle, (const char *)data, count, 0, &to, sizeof to);
    return sent >= 0 ? sent : last();
}

s32 chipsharp_net_port_recvfrom(uptr handle, u8 *data, s32 count, u32 *address, s32 *port)
{
    SOCKADDR_IN from = { 0 };
    int length = sizeof from;
    int got = recvfrom((SOCKET)handle, (char *)data, count, 0, &from, &length);
    if (got >= 0)
    {
        from_address(&from, address, port);
        return got;
    }

    int error = WSAGetLastError();
    if (error == WSAEMSGSIZE)
    {
        // longer than the buffer: filled with its first part, the rest dropped
        from_address(&from, address, port);
        return count;
    }

    // an ICMP port unreachable for an earlier datagram: no datagram for this one
    return error == WSAECONNRESET ? -NET_TIMEOUT : net_error(error);
}

void chipsharp_net_port_close(uptr handle)
{
    closesocket((SOCKET)handle);
}
