// ChipSharp runtime, shared by every runtime with an IP stack: the core of ChipSharp.Hardware's Net, what
// ChipSharp.Library's ChipRuntime.Net... functions are on a target whose file says "net": true. The stack itself is a
// small layer of each runtime's own under it (the port, below): on the PC Windows' sockets
// (src/ChipSharp.Runtime.Windows/chipsharp_net_windows.c, Winsock 2); ESP-IDF's lwIP on the ESP32-S3 and the ESP32
// (src/ChipSharp.Runtime.EspIdf/espidf_net.c, in the glue of a program that uses Net).
// Every port runs this same file, so what the PC's tests show of it is what each chip does.
//
// Freestanding: no headers and no C library; no heap (the socket table is static, sized here), so a program without a
// heap has it all. A program that never calls Net links none of it (each function and variable is in a section of its
// own, which the linker drops when nothing uses it). Clean under -Wall -Wextra -Werror with clang and with ESP-IDF's GCC.
//
// ---- What it keeps --------------------------------------------------------------------------------------------------
//
//   the socket table   CHIPSHARP_NET_SOCKETS slots (8 unless the port says otherwise), numbered 0, 1, ...: the
//                      program's socket numbers. Each slot is free, a TCP connection, a listener or a UDP socket, with
//                      the port's handle (a Winsock SOCKET is 64 bits on x64, so a pointer's width), whether a TCP
//                      connection's end was seen (the peer closed and every byte was read, or a reset), and the remote
//                      end: a connection's peer, a UDP socket's sender of the last datagram Receive gave, 0.0.0.0:0 for
//                      a listener
//   the last error     NetError's number (0 None, 1 Timeout, 2 NotFound, 3 Refused, 4 Unreachable, 5 Closed,
//                      6 NoNetwork, 7 NoSocket, 8 InUse, 9 NotSupported, 10 Failed: ChipSharp.Hardware's NetError), set
//                      by Resolve, Connect, Listen, Accept, Write, Read, OpenUdp, Send and Receive, 0 after one that did
//                      what it was asked; Available, IsConnected, Remote, Close, Error and MaxSockets leave it
//   the messages       what only the runtime can see stops the program with the exception .NET would throw
//                      (chipsharp_fail, each runtime's failures file): a socket number that is not open, one of the
//                      wrong kind (Accept of a connection, Read of a UDP socket, ...), and a call while the program
//                      holds the interrupts off (Interrupts.Off), when the stack cannot be waited for. ChipSharp.Library
//                      checked the host's length, the ports, the timeouts and a datagram's length already
//
// Timeouts are milliseconds on the port's clock, its deadlines worked out with unsigned differences, so its wrapping
// around does not matter. Every wait is the port's: the core asks it whether the socket is ready (select, poll), with
// what is left of the time, and tries again until it is or the time has run out; a timeout of 0 tries once.
//
// ---- The port: what each IP stack gives this core -------------------------------------------------------------------
//
// A port defines these functions; each returns at once (its sockets are non-blocking) except chipsharp_net_port_wait
// and chipsharp_net_port_resolve, which wait at most the time given. Each returns 0 or more, or a NetError's number
// negated: -1 (Timeout) is "nothing now" where it is not an error (a send buffer full, no byte or datagram waiting, no
// connection waiting). The bytes the core passes are lent for the call.
//
//   chipsharp_net_port_begin()               the first use, each time until it gives 0: the PC starts Winsock
//                                            (WSAStartup); ESP-IDF gives -NoNetwork until its network is started
//   chipsharp_net_port_now()                 milliseconds, for the deadlines (any start; wrapping)
//   chipsharp_net_port_can_wait()            0 when the program holds its interrupts off (Interrupts.Off), when the
//                                            stack's locks and waits are not allowed: the core stops the program then
//   chipsharp_net_port_resolve(name, count,  a name's first IPv4 address (not a dotted one: the core reads those), at
//       &address, timeout)                   most the timeout where the stack can keep one; 0, or -NotFound, -Timeout,
//                                            -NoNetwork
//   chipsharp_net_port_open(udp, &handle)    a new non-blocking socket, TCP or UDP; 0, or -NoSocket (the stack has
//                                            none left), ...
//   chipsharp_net_port_connect(h, address,   starts a TCP connection: 0 made, 1 in progress (wait for write, then
//       port)                                chipsharp_net_port_result), or -Refused, -Unreachable, ...
//   chipsharp_net_port_wait(h, what,         waits at most timeout for the socket to be readable (what 1: bytes, the
//       timeout)                             end, a datagram, a connection to accept) or writable (2: room to send,
//                                            or a connect finished either way): 1 ready, 0 the time ran out
//   chipsharp_net_port_result(h)             how a connect ended: 0 connected, or -Refused, -Timeout, ...
//   chipsharp_net_port_listen(h, port)       binds the TCP socket to the port and listens (on every interface on a
//                                            chip; the PC decides with CHIPSHARP_NET_LISTEN); 0, or -InUse, ...
//   chipsharp_net_port_accept(h, &accepted,  a connection that waits, as a new non-blocking socket, and its peer; 0,
//       &address, &port)                     -Timeout when none waits, or another error
//   chipsharp_net_port_send(h, data, count)  the bytes the stack takes now (0: its buffer is full), or -Closed, ...
//   chipsharp_net_port_recv(h, data, count,  the bytes that came, above 0; 0 at the peer's end (it closed, every byte
//       peek)                                read); -Timeout when none waits now; -Closed for a reset. peek 1 leaves
//                                            them there (IsConnected looks so)
//   chipsharp_net_port_available(h)          the bytes a read gives now (FIONREAD): for UDP, those of every datagram
//   chipsharp_net_port_bind(h, port)         binds a UDP socket to the port (0: any free one); 0, or -InUse, ...
//   chipsharp_net_port_sendto(h, address,    one datagram; its length, -Timeout when the stack cannot take it now, or
//       port, data, count)                   -NoNetwork, -Unreachable, -Failed
//   chipsharp_net_port_recvfrom(h, data,     the oldest datagram, cut to count (the rest dropped), and its sender: its
//       count, &address, &port)              length (0 for an empty one); -Timeout when none waits
//   chipsharp_net_port_close(h)              closes it: a TCP connection gracefully (a FIN after the bytes taken)
//
// An address is a u32, its first byte in the highest 8 bits (10.0.2.2 is 167772674); a port 0 to 65535.

typedef __UINT8_TYPE__ u8;
typedef __INT32_TYPE__ s32;
typedef __UINT32_TYPE__ u32;
typedef __UINTPTR_TYPE__ uptr;

__attribute__((noreturn)) void chipsharp_fail(const char *message);

// The port's functions (see the top).
s32 chipsharp_net_port_begin(void);
u32 chipsharp_net_port_now(void);
s32 chipsharp_net_port_can_wait(void);
s32 chipsharp_net_port_resolve(const u8 *name, s32 count, u32 *address, s32 timeout);
s32 chipsharp_net_port_open(s32 udp, uptr *handle);
s32 chipsharp_net_port_connect(uptr handle, u32 address, s32 port);
s32 chipsharp_net_port_wait(uptr handle, s32 what, s32 timeout);
s32 chipsharp_net_port_result(uptr handle);
s32 chipsharp_net_port_listen(uptr handle, s32 port);
s32 chipsharp_net_port_accept(uptr handle, uptr *accepted, u32 *address, s32 *port);
s32 chipsharp_net_port_send(uptr handle, const u8 *data, s32 count);
s32 chipsharp_net_port_recv(uptr handle, u8 *data, s32 count, s32 peek);
s32 chipsharp_net_port_available(uptr handle);
s32 chipsharp_net_port_bind(uptr handle, s32 port);
s32 chipsharp_net_port_sendto(uptr handle, u32 address, s32 port, const u8 *data, s32 count);
s32 chipsharp_net_port_recvfrom(uptr handle, u8 *data, s32 count, u32 *address, s32 *port);
void chipsharp_net_port_close(uptr handle);

// How many sockets may be open at once: the table's slots.
#ifndef CHIPSHARP_NET_SOCKETS
#define CHIPSHARP_NET_SOCKETS 8
#endif

// NetError's numbers (ChipSharp.Hardware's NetError, the same in every runtime).
#define NET_NONE 0
#define NET_TIMEOUT 1
#define NET_NOT_FOUND 2
#define NET_CLOSED 5
#define NET_NO_SOCKET 7
#define NET_FAILED 10

// A slot's kinds.
#define KIND_FREE 0
#define KIND_TCP 1
#define KIND_LISTENER 2
#define KIND_UDP 3

// What chipsharp_net_port_wait waits for.
#define WAIT_READ 1
#define WAIT_WRITE 2

// How long Send waits for a stack that cannot take a datagram now (it has no timeout of its own).
#define SEND_WAIT_MILLISECONDS 1000

typedef struct
{
    u8 kind;
    u8 ended;        // a TCP connection: nothing more will come (Read gave -1)
    uptr handle;     // the port's
    u32 address;     // the remote end
    s32 port;
} net_socket;

static net_socket sockets[CHIPSHARP_NET_SOCKETS];
static s32 last_error;
static s32 begun;

// ---- The messages ---------------------------------------------------------------------------------------------------

#define MESSAGE_SIZE 200

typedef struct
{
    char text[MESSAGE_SIZE + 1];
    unsigned int count;
} message;

static void put(message *m, const char *text)
{
    while (*text != 0 && m->count < MESSAGE_SIZE)
    {
        m->text[m->count++] = *text++;
    }
}

static void put_int(message *m, s32 number)
{
    char digits[12];
    unsigned int magnitude = number < 0 ? 0u - (unsigned int)number : (unsigned int)number;
    int n = 0;
    do
    {
        digits[n++] = (char)('0' + magnitude % 10u);
        magnitude /= 10u;
    } while (magnitude != 0);

    if (number < 0)
    {
        put(m, "-");
    }

    while (n > 0)
    {
        char digit[2] = { digits[--n], 0 };
        put(m, digit);
    }
}

// "System.InvalidOperationException: Net.<member>: socket <n> <what>"
__attribute__((noreturn)) static void fail_socket(const char *member, s32 socket, const char *what)
{
    message m;
    m.count = 0;
    put(&m, "System.InvalidOperationException: Net.");
    put(&m, member);
    put(&m, ": socket ");
    put_int(&m, socket);
    put(&m, what);
    m.text[m.count] = 0;
    chipsharp_fail(m.text);
}

// ---- The table --------------------------------------------------------------------------------------------------------

// The open socket <socket>, of a kind the member takes: a number that is not open stops the program.
static net_socket *open_socket(const char *member, s32 socket)
{
    if (socket < 0 || socket >= CHIPSHARP_NET_SOCKETS || sockets[socket].kind == KIND_FREE)
    {
        fail_socket(member, socket, " is not open.");
    }

    return &sockets[socket];
}

// The open TCP connection <socket>: a listener or a UDP socket stops the program, saying what to call instead.
static net_socket *connection(const char *member, const char *udp_instead, s32 socket)
{
    net_socket *s = open_socket(member, socket);
    if (s->kind == KIND_UDP)
    {
        fail_socket(member, socket, udp_instead);
    }

    if (s->kind == KIND_LISTENER)
    {
        fail_socket(member, socket, " is a listener: use the sockets Net.Accept gives.");
    }

    return s;
}

// The open UDP socket <socket>: a connection or a listener stops the program.
static net_socket *udp_socket(const char *member, const char *instead, s32 socket)
{
    net_socket *s = open_socket(member, socket);
    if (s->kind != KIND_UDP)
    {
        fail_socket(member, socket, instead);
    }

    return s;
}

// A free slot's number; -1 when every one is in use.
static s32 free_slot(void)
{
    for (s32 i = 0; i < CHIPSHARP_NET_SOCKETS; i++)
    {
        if (sockets[i].kind == KIND_FREE)
        {
            return i;
        }
    }

    return -1;
}

static s32 take(s32 slot, u8 kind, uptr handle, u32 address, s32 port)
{
    sockets[slot].kind = kind;
    sockets[slot].ended = 0;
    sockets[slot].handle = handle;
    sockets[slot].address = address;
    sockets[slot].port = port;
    return slot;
}

// ---- What every member does first ---------------------------------------------------------------------------------

// The stack, before any call of the port that may wait or take its lock: a program that holds its interrupts off
// stops with a message; then the port's first use. 0, or the error that the port's begin gave (NoNetwork).
static s32 ready(const char *member)
{
    if (!chipsharp_net_port_can_wait())
    {
        message m;
        m.count = 0;
        put(&m, "System.InvalidOperationException: Net.");
        put(&m, member);
        put(&m, " waits for the network, which it cannot do while Interrupts.Off holds the interrupts off: call it "
                "after Interrupts.Restore.");
        m.text[m.count] = 0;
        chipsharp_fail(m.text);
    }

    if (!begun)
    {
        s32 result = chipsharp_net_port_begin();
        if (result < 0)
        {
            return -result;
        }

        begun = 1;
    }

    return NET_NONE;
}

// The last error, and what the member returns with it.
static s32 failed(s32 error, s32 result)
{
    last_error = error;
    return result;
}

// The milliseconds left of <timeout> since <start>; 0 once it has passed.
static s32 left(u32 start, s32 timeout)
{
    u32 waited = chipsharp_net_port_now() - start;
    return waited >= (u32)timeout ? 0 : (s32)((u32)timeout - waited);
}

// Waits at most <timeout> for <handle> to be ready for <what>: 1 ready, 0 the time ran out, or an error negated.
static s32 wait_for(uptr handle, s32 what, s32 timeout)
{
    return timeout <= 0 ? 0 : chipsharp_net_port_wait(handle, what, timeout);
}

// <text>'s first <count> bytes as a dotted IPv4 address, four decimal numbers of 0 to 255 between dots, as
// ChipSharp.Hardware's IpAddress.TryParse reads one: 1 and the address, or 0.
static s32 dotted(const u8 *text, s32 count, u32 *address)
{
    u32 value = 0;
    u32 part = 0;
    s32 digits = 0;
    s32 dots = 0;
    for (s32 i = 0; i < count; i++)
    {
        u8 c = text[i];
        if (c >= '0' && c <= '9')
        {
            part = part * 10u + (u32)(c - '0');
            if (++digits > 3 || part > 255u)
            {
                return 0;
            }
        }
        else if (c == '.' && digits > 0 && dots < 3)
        {
            value = value << 8 | part;
            part = 0;
            digits = 0;
            dots++;
        }
        else
        {
            return 0;
        }
    }

    if (digits == 0 || dots != 3)
    {
        return 0;
    }

    *address = value << 8 | part;
    return 1;
}

// ---- Names ------------------------------------------------------------------------------------------------------------

u32 ChipSharp_Runtime_NetResolve(const u8 *host, s32 host_count, s32 timeout)
{
    u32 address = 0;
    if (dotted(host, host_count, &address))
    {
        return (u32)failed(NET_NONE, (s32)address);
    }

    s32 error = ready("Resolve");
    if (error != NET_NONE)
    {
        return (u32)failed(error, 0);
    }

    s32 result = chipsharp_net_port_resolve(host, host_count, &address, timeout);
    if (result < 0 || address == 0)
    {
        return (u32)failed(result < 0 ? -result : NET_NOT_FOUND, 0);
    }

    last_error = NET_NONE;
    return address;
}

// ---- TCP ----------------------------------------------------------------------------------------------------------

s32 ChipSharp_Runtime_NetConnect(u32 address, s32 port, s32 timeout)
{
    s32 error = ready("Connect");
    if (error != NET_NONE)
    {
        return failed(error, -1);
    }

    s32 slot = free_slot();
    if (slot < 0)
    {
        return failed(NET_NO_SOCKET, -1);
    }

    u32 start = chipsharp_net_port_now();
    uptr handle = 0;
    s32 result = chipsharp_net_port_open(0, &handle);
    if (result < 0)
    {
        return failed(-result, -1);
    }

    result = chipsharp_net_port_connect(handle, address, port);
    while (result == 1)
    {
        // in progress: writable once it ended, either way; then how it ended
        result = wait_for(handle, WAIT_WRITE, left(start, timeout));
        if (result == 1)
        {
            result = chipsharp_net_port_result(handle);
        }
        else if (result == 0)
        {
            result = left(start, timeout) > 0 ? 1 : -NET_TIMEOUT;
        }
    }

    if (result < 0)
    {
        chipsharp_net_port_close(handle);
        return failed(-result, -1);
    }

    last_error = NET_NONE;
    return take(slot, KIND_TCP, handle, address, port);
}

s32 ChipSharp_Runtime_NetListen(s32 port)
{
    s32 error = ready("Listen");
    if (error != NET_NONE)
    {
        return failed(error, -1);
    }

    s32 slot = free_slot();
    if (slot < 0)
    {
        return failed(NET_NO_SOCKET, -1);
    }

    uptr handle = 0;
    s32 result = chipsharp_net_port_open(0, &handle);
    if (result >= 0)
    {
        result = chipsharp_net_port_listen(handle, port);
        if (result < 0)
        {
            chipsharp_net_port_close(handle);
        }
    }

    if (result < 0)
    {
        return failed(-result, -1);
    }

    last_error = NET_NONE;
    return take(slot, KIND_LISTENER, handle, 0, 0);
}

s32 ChipSharp_Runtime_NetAccept(s32 listener, s32 timeout)
{
    net_socket *s = open_socket("Accept", listener);
    if (s->kind != KIND_LISTENER)
    {
        fail_socket("Accept", listener, " is not a listener.");
    }

    s32 error = ready("Accept");
    if (error != NET_NONE)
    {
        return failed(error, -1);
    }

    // no free slot: the connection waits in the stack's backlog until one is
    s32 slot = free_slot();
    if (slot < 0)
    {
        return failed(NET_NO_SOCKET, -1);
    }

    u32 start = chipsharp_net_port_now();
    for (;;)
    {
        uptr accepted = 0;
        u32 address = 0;
        s32 port = 0;
        s32 result = chipsharp_net_port_accept(s->handle, &accepted, &address, &port);
        if (result >= 0)
        {
            last_error = NET_NONE;
            return take(slot, KIND_TCP, accepted, address, port);
        }

        if (result != -NET_TIMEOUT)
        {
            return failed(-result, -1);
        }

        result = wait_for(s->handle, WAIT_READ, left(start, timeout));
        if (result < 0)
        {
            return failed(-result, -1);
        }

        if (result == 0 && left(start, timeout) == 0)
        {
            return failed(NET_TIMEOUT, -1);
        }
    }
}

s32 ChipSharp_Runtime_NetWrite(s32 socket, const u8 *data, s32 count, s32 timeout)
{
    net_socket *s = connection("Write", " is a UDP socket: use Net.Send.", socket);
    s32 error = ready("Write");
    if (error != NET_NONE)
    {
        return failed(error, 0);
    }

    u32 start = chipsharp_net_port_now();
    s32 taken = 0;
    while (taken < count)
    {
        s32 result = chipsharp_net_port_send(s->handle, data + taken, count - taken);
        if (result < 0)
        {
            return failed(-result, taken);
        }

        taken += result;
        if (result == 0)
        {
            // the send buffer is full: room, or the time runs out
            result = wait_for(s->handle, WAIT_WRITE, left(start, timeout));
            if (result < 0)
            {
                return failed(-result, taken);
            }

            if (result == 0 && left(start, timeout) == 0)
            {
                return failed(NET_TIMEOUT, taken);
            }
        }
    }

    last_error = NET_NONE;
    return taken;
}

s32 ChipSharp_Runtime_NetRead(s32 socket, u8 *data, s32 count, s32 timeout)
{
    net_socket *s = connection("Read", " is a UDP socket: use Net.Receive.", socket);
    if (s->ended)
    {
        return failed(NET_CLOSED, -1);
    }

    s32 error = ready("Read");
    if (error != NET_NONE)
    {
        return failed(error, 0);
    }

    if (count <= 0)
    {
        return failed(NET_NONE, 0);
    }

    u32 start = chipsharp_net_port_now();
    for (;;)
    {
        s32 result = chipsharp_net_port_recv(s->handle, data, count, 0);
        if (result > 0)
        {
            last_error = NET_NONE;
            return result;
        }

        if (result != -NET_TIMEOUT)
        {
            // 0, the peer's end with every byte read, or a reset: nothing more will come
            s->ended = 1;
            return failed(result == 0 ? NET_CLOSED : -result, -1);
        }

        result = wait_for(s->handle, WAIT_READ, left(start, timeout));
        if (result < 0)
        {
            s->ended = 1;
            return failed(-result, -1);
        }

        if (result == 0 && left(start, timeout) == 0)
        {
            return failed(NET_TIMEOUT, 0);
        }
    }
}

s32 ChipSharp_Runtime_NetAvailable(s32 socket)
{
    net_socket *s = open_socket("Available", socket);
    if (s->kind == KIND_LISTENER || s->ended)
    {
        return 0;
    }

    ready("Available");
    s32 result = chipsharp_net_port_available(s->handle);
    return result < 0 ? 0 : result;
}

s32 ChipSharp_Runtime_NetConnected(s32 socket)
{
    // a closed number, a listener and a UDP socket are not connected
    if (socket < 0 || socket >= CHIPSHARP_NET_SOCKETS || sockets[socket].kind != KIND_TCP || sockets[socket].ended)
    {
        return 0;
    }

    net_socket *s = &sockets[socket];
    ready("IsConnected");

    // a byte waiting, or none yet: connected; the end with every byte read, or a reset: not, and Read says -1 from now
    u8 byte;
    s32 result = chipsharp_net_port_recv(s->handle, &byte, 1, 1);
    if (result > 0 || result == -NET_TIMEOUT)
    {
        return 1;
    }

    s->ended = 1;
    return 0;
}

u32 ChipSharp_Runtime_NetRemoteAddress(s32 socket)
{
    return open_socket("Remote", socket)->address;
}

s32 ChipSharp_Runtime_NetRemotePort(s32 socket)
{
    return open_socket("Remote", socket)->port;
}

// ---- UDP ----------------------------------------------------------------------------------------------------------

s32 ChipSharp_Runtime_NetOpenUdp(s32 local_port)
{
    s32 error = ready("OpenUdp");
    if (error != NET_NONE)
    {
        return failed(error, -1);
    }

    s32 slot = free_slot();
    if (slot < 0)
    {
        return failed(NET_NO_SOCKET, -1);
    }

    uptr handle = 0;
    s32 result = chipsharp_net_port_open(1, &handle);
    if (result >= 0)
    {
        result = chipsharp_net_port_bind(handle, local_port);
        if (result < 0)
        {
            chipsharp_net_port_close(handle);
        }
    }

    if (result < 0)
    {
        return failed(-result, -1);
    }

    last_error = NET_NONE;
    return take(slot, KIND_UDP, handle, 0, 0);
}

s32 ChipSharp_Runtime_NetSend(s32 socket, u32 address, s32 port, const u8 *data, s32 count)
{
    net_socket *s = udp_socket("Send", " is not a UDP socket: use Net.Write.", socket);
    s32 error = ready("Send");
    if (error != NET_NONE)
    {
        return failed(error, 0);
    }

    u32 start = chipsharp_net_port_now();
    for (;;)
    {
        s32 result = chipsharp_net_port_sendto(s->handle, address, port, data, count);
        if (result >= 0)
        {
            return failed(NET_NONE, 1);
        }

        if (result != -NET_TIMEOUT)
        {
            return failed(-result, 0);
        }

        // the stack cannot take it now: a while for room, then it failed
        result = wait_for(s->handle, WAIT_WRITE, left(start, SEND_WAIT_MILLISECONDS));
        if (result <= 0 && left(start, SEND_WAIT_MILLISECONDS) == 0)
        {
            return failed(NET_FAILED, 0);
        }
    }
}

s32 ChipSharp_Runtime_NetReceive(s32 socket, u8 *data, s32 count, s32 timeout)
{
    net_socket *s = udp_socket("Receive", " is not a UDP socket: use Net.Read.", socket);
    s32 error = ready("Receive");
    if (error != NET_NONE)
    {
        return failed(error, 0);
    }

    u32 start = chipsharp_net_port_now();
    for (;;)
    {
        u32 address = 0;
        s32 port = 0;
        s32 result = chipsharp_net_port_recvfrom(s->handle, data, count, &address, &port);
        if (result >= 0)
        {
            s->address = address;
            s->port = port;
            last_error = NET_NONE;
            return result;
        }

        if (result != -NET_TIMEOUT)
        {
            return failed(-result, 0);
        }

        result = wait_for(s->handle, WAIT_READ, left(start, timeout));
        if (result < 0)
        {
            return failed(-result, 0);
        }

        if (result == 0 && left(start, timeout) == 0)
        {
            return failed(NET_TIMEOUT, 0);
        }
    }
}

// ---- Both -----------------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_NetClose(s32 socket)
{
    if (socket < 0 || socket >= CHIPSHARP_NET_SOCKETS || sockets[socket].kind == KIND_FREE)
    {
        return;
    }

    ready("Close");
    chipsharp_net_port_close(sockets[socket].handle);
    sockets[socket].kind = KIND_FREE;
}

s32 ChipSharp_Runtime_NetError(void)
{
    return last_error;
}

s32 ChipSharp_Runtime_NetSockets(void)
{
    return CHIPSHARP_NET_SOCKETS;
}
