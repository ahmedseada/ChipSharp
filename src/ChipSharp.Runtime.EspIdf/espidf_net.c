// The IP stack under ChipSharp.Hardware's Net in a program built with ESP-IDF (src/ChipSharp.Abstractions/EspIdfBuild.cs,
// the feature Net): ESP-IDF's lwIP, through its sockets. This is the port of the shared core
// (src/ChipSharp.Runtime.Shared/chipsharp_net.c, whose top says what a port is; the glue compiles it beside this file):
// every function returns at once, its sockets non-blocking (O_NONBLOCK), but chipsharp_net_port_wait (lwip_select) and
// chipsharp_net_port_resolve (lwIP's DNS client, waited for on an event group). Only a program that uses Net has this
// file and the core (EspIdfXtensaRuntime.Glue), and the sdkconfig lines of sdkconfig.net, so every other program of the
// board is built as before.
//
// Sources: ESP-IDF v6.1.1 (components/lwip): lwip/src/api/sockets.c (lwip_ioctl's FIONREAD, lines 3838-3889, needs
// LWIP_SO_RCVBUF: sdkconfig.net), lwip/src/core/dns.c and include/lwip/dns.h (dns_gethostbyname_addrtype, line 111, and
// its callback, line 103, which runs in lwIP's tcpip thread), port/include/lwipopts.h (LWIP_SOCKET_OFFSET at FD_SETSIZE
// less CONFIG_LWIP_MAX_SOCKETS, line 996: the sockets' numbers, 54 for the first with the default 10; SO_REUSE, line
// 1042); Kconfig (LWIP_MAX_SOCKETS 10, line 137: the core's 8 leave two); components/esp_netif/include/esp_netif.h
// (esp_netif_tcpip_exec, line 1133: a function run in the tcpip thread's context, which dns_gethostbyname needs whether
// or not LWIP_TCPIP_CORE_LOCKING is on; esp_netif_get_default_netif, line 265; the DNS and IP information, lines
// 403-789). The networking handoff of 2026-12-22, section 4.2, and its probe in Espressif's QEMU (non-blocking connect,
// select, FIONREAD and the DNS behaviour all ran there).
//
// What it does that the PC's port does not:
//   - the network must be up: until the Wi-Fi glue (espidf_wifi.c) has started it at the first Wifi.Connect, ESP-IDF
//     has no default interface, and chipsharp_net_port_begin says NoNetwork (lwIP is never called before
//     esp_netif_init); after that lwIP's own errors say what is missing (EHOSTUNREACH when not joined: Unreachable)
//   - names: lwIP's getaddrinfo keeps no timeout of its own (about 7 s with one server: DNS_MAX_RETRIES 4, its timer 1 s)
//     and gives the same EAI_FAIL for "no such name" and "no answer" (lwip/src/api/netdb.c line 431; the probe: 7 ms and
//     7,022 ms), so Resolve asks lwIP's DNS client itself: dns_gethostbyname in the tcpip thread with a callback that
//     sets an event group's bit, waits the program's time for it, and says NotFound for an answer of no address before
//     the time ran out, Timeout after. The callback writes only static state tagged with the query's number, so a late
//     answer to an abandoned query is dropped
//   - the network "openeth" (QEMU's OpenCores MAC, a test board's): slirp's own DNS server (10.0.2.3) resolved nothing
//     in the probe, so Resolve asks the gateway (10.0.2.2, the PC's 127.0.0.1:53, where a test's stand-in answers): the
//     main DNS server is set to the gateway before each query (the handoff's decision 9). The network "wifi" keeps what
//     the router's DHCP gave
//   - a refused connection: lwIP gives ECONNRESET for the RST a closed port answers a SYN with (tcp_in.c, SYN_SENT):
//     Refused there. Slirp (QEMU) answers nothing for a closed port: a timeout
//   - Interrupts.Off: lwIP's calls take a mutex and message the tcpip thread, which an interrupt, or code with the
//     interrupts held off, may not: chipsharp_net_port_can_wait is espidf_xtensa.c's test, written again here (not an
//     interrupt's handler, the interrupt level 0, the scheduler running), so that file stays as it is for programs
//     without Net
//
// Threads: the program's task calls these; lwIP runs in its tcpip thread (core 0) and takes ESP-IDF's heap for its
// buffers; the bytes are copied in and out in each call, so no managed reference reaches ESP-IDF.
#include <errno.h>
#include <stdint.h>
#include <string.h>
#include "freertos/FreeRTOS.h"
#include "freertos/event_groups.h"
#include "freertos/task.h"
#include "esp_netif.h"
#include "lwip/dns.h"
#include "lwip/ip_addr.h"
#include "lwip/sockets.h"

typedef uint8_t u8;
typedef int32_t s32;
typedef uint32_t u32;
typedef uintptr_t uptr;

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

#define BACKLOG 4           // connections that wait for Accept
#define NAME_BYTES 253      // the most bytes of a host's name (ChipSharp.Library's limit)
#define DNS_DONE BIT0

// lwIP's DNS client's answer (see the top): the query's number, and its address, the first byte highest, or 0.
static StaticEventGroup_t dns_events_memory;
static EventGroupHandle_t dns_events;
static volatile u32 dns_query;
static volatile u32 dns_answer;

// An errno as NetError's number, negated (chipsharp_net.c's port convention).
static s32 net_error(int error)
{
    switch (error)
    {
        case EAGAIN:
#if EWOULDBLOCK != EAGAIN
        case EWOULDBLOCK:
#endif
        case ETIMEDOUT:
            return -NET_TIMEOUT;
        case ECONNREFUSED:
            return -NET_REFUSED;
        case EHOSTUNREACH:
        case ENETUNREACH:
            return -NET_UNREACHABLE;
        case ECONNRESET:
        case ECONNABORTED:
        case ENOTCONN:
        case EPIPE:
            return -NET_CLOSED;
        case ENETDOWN:
            return -NET_NO_NETWORK;
        case ENFILE:
        case EMFILE:
        case ENOBUFS:
        case ENOMEM:
            return -NET_NO_SOCKET;
        case EADDRINUSE:
            return -NET_IN_USE;
        default:
            return -NET_FAILED;
    }
}

static struct sockaddr_in address_of(u32 address, s32 port)
{
    struct sockaddr_in in;
    memset(&in, 0, sizeof in);
    in.sin_len = sizeof in;
    in.sin_family = AF_INET;
    in.sin_port = lwip_htons((u16_t)port);
    in.sin_addr.s_addr = lwip_htonl(address);
    return in;
}

static void from_address(const struct sockaddr_in *in, u32 *address, s32 *port)
{
    *address = lwip_ntohl(in->sin_addr.s_addr);
    *port = lwip_ntohs(in->sin_port);
}

s32 chipsharp_net_port_begin(void)
{
    // the Wi-Fi glue makes the default interface when it starts the network (esp_netif_init before it)
    if (esp_netif_get_default_netif() == NULL)
    {
        return -NET_NO_NETWORK;
    }

    if (dns_events == NULL)
    {
        dns_events = xEventGroupCreateStatic(&dns_events_memory);
    }

    return 0;
}

u32 chipsharp_net_port_now(void)
{
    return (u32)(xTaskGetTickCount() * portTICK_PERIOD_MS);
}

s32 chipsharp_net_port_can_wait(void)
{
#if defined(__XTENSA__)
    unsigned int ps;
    __asm__ volatile("rsr %0, PS" : "=r"(ps));
    unsigned int level = ps & 0xfu;
#else
    unsigned int status;
    __asm__ volatile("csrr %0, mstatus" : "=r"(status));
    unsigned int level = (status & 0x8u) == 0; // mstatus.MIE off: the interrupts held off
#endif
    return !xPortInIsrContext() && level == 0 && xTaskGetSchedulerState() == taskSCHEDULER_RUNNING;
}

// ---- Names ------------------------------------------------------------------------------------------------------------

typedef struct
{
    const char *name;
    ip_addr_t address;
    err_t result;
    u32 query;
} dns_call;

// lwIP's answer, in its tcpip thread: kept only for the query asked last.
static void dns_found(const char *name, const ip_addr_t *address, void *argument)
{
    (void)name;
    u32 query = (u32)(uintptr_t)argument;
    if (query != dns_query)
    {
        return; // a query whose time ran out: dropped
    }

    dns_answer = address != NULL && IP_IS_V4(address) ? lwip_ntohl(ip_2_ip4(address)->addr) : 0;
    xEventGroupSetBits(dns_events, DNS_DONE);
}

// In the tcpip thread (esp_netif_tcpip_exec): the network "openeth"'s DNS server set to the gateway, then the query.
static esp_err_t dns_start(void *context)
{
    dns_call *call = context;
#if CHIPSHARP_NET_openeth
    esp_netif_t *netif = esp_netif_get_default_netif();
    esp_netif_ip_info_t ip;
    if (netif != NULL && esp_netif_get_ip_info(netif, &ip) == ESP_OK && ip.gw.addr != 0)
    {
        ip_addr_t gateway = IPADDR4_INIT(ip.gw.addr);
        dns_setserver(0, &gateway);
    }
#endif
    call->result = dns_gethostbyname_addrtype(call->name, &call->address, dns_found, (void *)(uintptr_t)call->query,
        LWIP_DNS_ADDRTYPE_IPV4);
    return ESP_OK;
}

s32 chipsharp_net_port_resolve(const u8 *name, s32 count, u32 *address, s32 timeout)
{
    char text[NAME_BYTES + 1];
    if (count < 1 || count > NAME_BYTES)
    {
        return -NET_NOT_FOUND;
    }

    memcpy(text, name, (size_t)count);
    text[count] = 0;
    dns_call call;
    memset(&call, 0, sizeof call);
    call.name = text;
    call.query = dns_query + 1;
    dns_query = call.query;
    xEventGroupClearBits(dns_events, DNS_DONE);
    if (esp_netif_tcpip_exec(dns_start, &call) != ESP_OK)
    {
        return -NET_FAILED;
    }

    if (call.result == ERR_OK)
    {
        // known already (lwIP's cache, or the name a number)
        *address = IP_IS_V4(&call.address) ? lwip_ntohl(ip_2_ip4(&call.address)->addr) : 0;
        return *address != 0 ? 0 : -NET_NOT_FOUND;
    }

    if (call.result != ERR_INPROGRESS)
    {
        return call.result == ERR_ARG ? -NET_NOT_FOUND : -NET_FAILED;
    }

    TickType_t ticks = pdMS_TO_TICKS(timeout) + 1;
    if ((xEventGroupWaitBits(dns_events, DNS_DONE, pdTRUE, pdTRUE, ticks) & DNS_DONE) == 0)
    {
        dns_query = call.query + 1; // the answer, if it comes, is dropped
        return -NET_TIMEOUT;
    }

    *address = dns_answer;
    return *address != 0 ? 0 : -NET_NOT_FOUND;
}

// ---- Sockets ----------------------------------------------------------------------------------------------------------

s32 chipsharp_net_port_open(s32 udp, uptr *handle)
{
    int s = lwip_socket(AF_INET, udp ? SOCK_DGRAM : SOCK_STREAM, udp ? IPPROTO_UDP : IPPROTO_TCP);
    if (s < 0)
    {
        return net_error(errno);
    }

    int flags = lwip_fcntl(s, F_GETFL, 0);
    if (flags < 0 || lwip_fcntl(s, F_SETFL, flags | O_NONBLOCK) < 0)
    {
        s32 error = net_error(errno);
        lwip_close(s);
        return error;
    }

    *handle = (uptr)s;
    return 0;
}

s32 chipsharp_net_port_connect(uptr handle, u32 address, s32 port)
{
    struct sockaddr_in to = address_of(address, port);
    if (lwip_connect((int)handle, (struct sockaddr *)&to, sizeof to) == 0)
    {
        return 0;
    }

    return errno == EINPROGRESS ? 1 : net_error(errno);
}

s32 chipsharp_net_port_wait(uptr handle, s32 what, s32 timeout)
{
    int s = (int)handle;
    fd_set ready;
    fd_set failed;
    FD_ZERO(&ready);
    FD_ZERO(&failed);
    FD_SET(s, &ready);
    FD_SET(s, &failed);
    struct timeval time = { .tv_sec = timeout / 1000, .tv_usec = timeout % 1000 * 1000 };
    int result = what == 1 ? lwip_select(s + 1, &ready, NULL, &failed, &time)
                           : lwip_select(s + 1, NULL, &ready, &failed, &time);
    if (result < 0)
    {
        return net_error(errno);
    }

    return result > 0 ? 1 : 0;
}

s32 chipsharp_net_port_result(uptr handle)
{
    int error = 0;
    socklen_t length = sizeof error;
    if (lwip_getsockopt((int)handle, SOL_SOCKET, SO_ERROR, &error, &length) != 0)
    {
        return net_error(errno);
    }

    // a SYN answered with a RST: lwIP's ERR_RST, ECONNRESET (see the top)
    return error == 0 ? 0 : error == ECONNRESET ? -NET_REFUSED : net_error(error);
}

s32 chipsharp_net_port_listen(uptr handle, s32 port)
{
    int s = (int)handle;
    int on = 1;
    lwip_setsockopt(s, SOL_SOCKET, SO_REUSEADDR, &on, sizeof on); // a port whose last connection waits (TIME_WAIT)
    struct sockaddr_in at = address_of(0, port);                  // every interface: the station's, an access point's
    if (lwip_bind(s, (struct sockaddr *)&at, sizeof at) != 0 || lwip_listen(s, BACKLOG) != 0)
    {
        return net_error(errno);
    }

    return 0;
}

s32 chipsharp_net_port_accept(uptr handle, uptr *accepted, u32 *address, s32 *port)
{
    struct sockaddr_in from;
    memset(&from, 0, sizeof from);
    socklen_t length = sizeof from;
    int s = lwip_accept((int)handle, (struct sockaddr *)&from, &length);
    if (s < 0)
    {
        return net_error(errno);
    }

    int flags = lwip_fcntl(s, F_GETFL, 0);
    lwip_fcntl(s, F_SETFL, (flags < 0 ? 0 : flags) | O_NONBLOCK);
    *accepted = (uptr)s;
    from_address(&from, address, port);
    return 0;
}

s32 chipsharp_net_port_send(uptr handle, const u8 *data, s32 count)
{
    ssize_t sent = lwip_send((int)handle, data, (size_t)count, 0);
    if (sent >= 0)
    {
        return (s32)sent;
    }

    return errno == EAGAIN || errno == EWOULDBLOCK ? 0 : net_error(errno);
}

s32 chipsharp_net_port_recv(uptr handle, u8 *data, s32 count, s32 peek)
{
    ssize_t got = lwip_recv((int)handle, data, (size_t)count, MSG_DONTWAIT | (peek ? MSG_PEEK : 0));
    return got >= 0 ? (s32)got : net_error(errno);
}

s32 chipsharp_net_port_available(uptr handle)
{
    int count = 0;
    if (lwip_ioctl((int)handle, FIONREAD, &count) != 0)
    {
        return net_error(errno);
    }

    return count;
}

s32 chipsharp_net_port_bind(uptr handle, s32 port)
{
    struct sockaddr_in at = address_of(0, port);
    return lwip_bind((int)handle, (struct sockaddr *)&at, sizeof at) == 0 ? 0 : net_error(errno);
}

s32 chipsharp_net_port_sendto(uptr handle, u32 address, s32 port, const u8 *data, s32 count)
{
    struct sockaddr_in to = address_of(address, port);
    ssize_t sent = lwip_sendto((int)handle, data, (size_t)count, 0, (struct sockaddr *)&to, sizeof to);
    return sent >= 0 ? (s32)sent : net_error(errno);
}

s32 chipsharp_net_port_recvfrom(uptr handle, u8 *data, s32 count, u32 *address, s32 *port)
{
    struct sockaddr_in from;
    memset(&from, 0, sizeof from);
    socklen_t length = sizeof from;
    // lwIP gives the datagram cut to the buffer and drops the rest, as recvfrom does elsewhere
    ssize_t got = lwip_recvfrom((int)handle, data, (size_t)count, MSG_DONTWAIT, (struct sockaddr *)&from, &length);
    if (got < 0)
    {
        return net_error(errno);
    }

    from_address(&from, address, port);
    return (s32)got;
}

void chipsharp_net_port_close(uptr handle)
{
    lwip_close((int)handle);
}
